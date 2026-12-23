import { useState } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { useOutletContext } from 'react-router';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { ApiError, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { CurrentUser } from '../api/session';
import { DateInput } from '../components/DateInput';
import { ErrorBanner } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { NEW_MODE, useGuardedSelection } from '../components/useGuardedSelection';
import { t, type TextKey } from '../i18n';
import { formatAmount } from './cashApi';
import { resolvedFromKey } from './JournalEntriesPage';
import { downloadFile } from './paymentOrderApi';
import { isoToRo } from '../partners/partnerModel';
import { cleanLines, commonComponents, linesProblem, newLine, optional, startingLines, todayIso, versionChain, type LineInput } from './postingModelModel';
import { LoadError } from '../components/LoadError';
import { useExclusive } from '../components/useExclusive';

type Model = components['schemas']['PostingModelDto'];
type Variant = components['schemas']['PostingVariantDto'];
type AccountKey = components['schemas']['AccountKeyDto'];

const modelKeys = { all: ['finance', 'posting-models'] as const };

/** Dimensiunile copiate de o linie (masca de biti din model) ca text: partener, angajat, centru de cost, proiect, gestiune, santier. */
export function dimensionsText(mask: number): string {
  const names: [number, TextKey][] = [
    [1, 'models.dim.partner'],
    [2, 'models.dim.employee'],
    [4, 'models.dim.costCenter'],
    [8, 'models.dim.project'],
    [16, 'models.dim.warehouse'],
    [32, 'models.dim.site'],
  ];
  const picked = names.filter(([bit]) => (mask & bit) !== 0).map(([, key]) => t(key));
  return picked.length === 0 ? '—' : picked.length === names.length ? t('models.dim.all') : picked.join(', ');
}

/**
 * Contabilitate › Modele de contare (02.02, C2 3.2, 4.2; macheta c2-03): evenimentele cu model, variantele lor in ordinea incercarii, liniile
 * variantei (componenta, filtrul, partea, cheia, contul implicit, gruparea, dimensiunile), modificarea liniilor si simularea pe o nota reala.
 * Cu Fin.PostingModel.Manage se creeaza si variante noi (de exemplu „Chitanta” cu tipul de document Finance.Receipt in modelul incasarilor)
 * si modele noi pentru tipurile de eveniment fara model; conditiile unei variante se modifica, varianta se opreste sau (nefolosita) se sterge,
 * iar varianta folosita de note primeste o versiune noua cu data de la care se aplica, vizibila in istoric. Exportul Excel cuprinde toate modelele.
 */
export function PostingModelsPage() {
  const user = useOutletContext<CurrentUser>();
  const models = useQuery({ queryKey: modelKeys.all, queryFn: async () => unwrap(await api.GET('/api/finance/posting-models')) });
  const [search, setSearch] = useState('');
  const list = (models.data ?? []).filter((m) => `${m.name} ${m.eventType}`.toLowerCase().includes(search.trim().toLowerCase()));
  // UI-12, UI-18: modelul deschis implicit se tine minte, iar alta alegere intreaba inainte sa piarda modificarile nesalvate.
  const {
    selected,
    current,
    select,
    set: setPicked,
  } = useGuardedSelection<number, 'new'>(
    list.map((m) => m.id),
    NEW_MODE,
  );
  const modelId = selected === 'new' ? 'new' : current;
  const canManage = user.permissions.includes('Fin.PostingModel.Manage');
  const exclusive = useExclusive();
  const [exportError, setExportError] = useState<string | undefined>();
  const exportModels = exclusive(async () => {
    try {
      const f = unwrap(await api.GET('/api/finance/posting-models/export'));
      downloadFile({ fileName: f.fileName, contentType: f.contentType, contentBase64: f.content });
      setExportError(undefined);
    } catch (e) {
      setExportError(e instanceof ApiError ? e.message : t('models.exportFailed'));
    }
  });

  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.accounting')} › {t('menu.entriesSection')} › {t('menu.postingModels')}
      </div>
      <div className="head">
        <div>
          <h1>{t('models.title')}</h1>
          <div className="sub2">{t('models.subtitle')}</div>
        </div>
        <div className="actions">
          <button type="button" className="btn" onClick={() => void exportModels()}>
            {t('models.export')}
          </button>
          {canManage && (
            <button type="button" className="btn primary" onClick={() => void select('new')}>
              <Plus size={16} aria-hidden="true" />
              {t('models.newModel')}
            </button>
          )}
        </div>
      </div>
      <ErrorBanner message={exportError} />
      {models.isError && <LoadError message={models.error.message} onRetry={() => void models.refetch()} />}
      <div className="split">
        <section className="card" aria-label={t('models.title')}>
          <input className="cell-input wide-input" placeholder={t('models.search')} value={search} onChange={(e) => setSearch(e.target.value)} />
          <table className="partner-list cash-list">
            <tbody>
              {list.map((m) => (
                <tr key={m.id} className={m.id === modelId ? 'picked' : undefined} onClick={() => void select(m.id)}>
                  <td>
                    <span className="strong">{m.name}</span>
                    <div className="muted small mono">{m.eventType}</div>
                  </td>
                  <td className="small">{t('models.variants', { count: m.variantCount })}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        {modelId === 'new' ? (
          <NewModel templateId={models.data?.[0]?.id} onCancel={() => setPicked(undefined)} onCreated={setPicked} />
        ) : (
          modelId !== undefined && <ModelDetail key={modelId} id={modelId} canManage={canManage} />
        )}
      </div>
    </div>
  );
}

export function ModelDetail({ id, canManage }: { readonly id: number; readonly canManage: boolean }) {
  const model = useQuery({
    queryKey: [...modelKeys.all, id],
    queryFn: async () => unwrap(await api.GET('/api/finance/posting-models/{id}', { params: { path: { id } } })),
  });
  const [variantId, setVariantId] = useState<number | undefined>();
  const [adding, setAdding] = useState(false);
  /**
   * Alta varianta sau varianta noua inlocuieste editorul deschis: modificarile nesalvate se pierd numai cu acordul utilizatorului
   * (UI-18). Fiecare schimbare trecuta pe aici demonteaza editorul intrebat (liniile variantei ori varianta noua).
   */
  const guarded = (change: () => void) => {
    void unsavedChanges.confirmReplace().then((discard) => {
      if (discard) change();
    });
  };
  const m = model.data;
  if (m === undefined) {
    return (
      <section className="card">
        {model.isError ? (
          <LoadError message={model.error.message} onRetry={() => void model.refetch()} />
        ) : (
          <p role="status" className="muted">
            {t('app.loading')}
          </p>
        )}
      </section>
    );
  }
  const variant = m.variants.find((v) => v.id === variantId) ?? m.variants.find((v) => v.isActive) ?? m.variants[0];
  /** Varianta deja deschisa nu inlocuieste nimic, deci nu intreaba; alta varianta inchide si formularul variantei noi. */
  const show = (next: number) => {
    if (!adding && next === variant?.id) return;
    guarded(() => {
      setAdding(false);
      setVariantId(next);
    });
  };
  return (
    <section className="card" aria-label={m.name}>
      <h2>
        {m.name} <span className="muted mono small">{m.eventType}</span> {m.isSystem && <span className="pill">{t('models.shipped')}</span>}
      </h2>
      <p className="muted small">{t('models.journal', { journal: `${m.journalCode} · ${m.journalName}` })}</p>
      <div className="chips" role="group" aria-label={t('models.variant')}>
        {m.variants.map((v) => (
          <button key={v.id} type="button" className={v.id === variant?.id ? 'chip on' : 'chip'} onClick={() => show(v.id)}>
            {v.priority} · {v.name}
            {v.isActive ? '' : ` (${t('models.inactive')})`}
          </button>
        ))}
        {canManage && !adding && (
          <button type="button" className="chip" onClick={() => guarded(() => setAdding(true))}>
            <Plus size={14} aria-hidden="true" />
            {t('models.newVariant')}
          </button>
        )}
      </div>
      {adding ? (
        <NewVariant
          model={m}
          from={variant}
          onCancel={() => setAdding(false)}
          onCreated={(id) => {
            setAdding(false);
            setVariantId(id);
          }}
        />
      ) : (
        variant !== undefined && (
          <>
            <VariantLines key={`${variant.id}-${variant.rowVersion}`} model={m} variant={variant} canManage={canManage} onVersion={setVariantId} />
            <VariantHistory variants={m.variants} current={variant} onPick={show} />
          </>
        )
      )}
      <Simulation />
    </section>
  );
}

function conditions(v: Variant): string {
  const parts = [
    v.requiredFlags != null ? t('models.requires', { flags: v.requiredFlags }) : undefined,
    v.forbiddenFlags != null ? t('models.forbids', { flags: v.forbiddenFlags }) : undefined,
    v.partnerKind != null ? t(`roles.kind.${String(v.partnerKind)}` as TextKey) : undefined,
    v.documentType ?? undefined,
  ].filter((x) => x !== undefined);
  return parts.length === 0 ? t('models.noConditions') : parts.join(' · ');
}

/** Perioada unei versiuni: „de la 01.07.2026” sau „01.07.2026 – 30.11.2026”. */
function period(v: Variant): string {
  return v.validTo == null ? t('models.since', { from: isoToRo(v.validFrom) }) : `${isoToRo(v.validFrom)} – ${isoToRo(v.validTo)}`;
}

/** Istoricul versiunilor variantei alese (C2 3.2 „Versiuni”): perioada, starea si cate note a produs fiecare versiune. */
function VariantHistory({
  variants,
  current,
  onPick,
}: {
  readonly variants: readonly Variant[];
  readonly current: Variant;
  readonly onPick: (id: number) => void;
}) {
  const chain = versionChain(variants, current.id);
  if (chain.length < 2) return null;
  return (
    <div>
      <h3>{t('models.history')}</h3>
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th scope="col">{t('models.period')}</th>
            <th scope="col">{t('models.variantName')}</th>
            <th scope="col" className="num">
              {t('models.entries')}
            </th>
          </tr>
        </thead>
        <tbody>
          {[...chain].reverse().map((v) => (
            <tr key={v.id} className={v.id === current.id ? 'picked' : undefined} onClick={() => onPick(v.id)}>
              <td>{period(v)}</td>
              <td>
                {v.priority} · {v.name}
                {v.isActive ? '' : ` (${t('models.inactive')})`}
              </td>
              <td className="num">{v.entryCount}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export function VariantLines({
  model,
  variant,
  canManage,
  onVersion,
}: {
  readonly model: Model;
  readonly variant: Variant;
  readonly canManage: boolean;
  readonly onVersion: (id: number) => void;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [editing, setEditing] = useState(false);
  const [editingConditions, setEditingConditions] = useState(false);
  const [lines, setLines] = useState<LineInput[]>(() => variant.lines.map((l) => ({ ...l })));
  const [initialLines] = useState(() => JSON.stringify(lines));
  // UI-18: liniile schimbate in editor sunt modificari nesalvate pana la salvare sau renuntare.
  useUnsavedChanges(editing && JSON.stringify(lines) !== initialLines);
  const used = variant.entryCount > 0;
  const [effectiveFrom, setEffectiveFrom] = useState(todayIso);
  const [error, setError] = useState<string | undefined>();
  const save = exclusive(async () => {
    const problem = linesProblem(lines);
    setError(problem === undefined ? undefined : t(problem));
    if (problem !== undefined) return;
    try {
      const saved = unwrap(
        await api.PUT('/api/finance/posting-variants/{id}/lines', {
          params: { path: { id: variant.id } },
          body: { variantId: variant.id, lines: cleanLines(lines), rowVersion: variant.rowVersion, effectiveFrom: used ? effectiveFrom : null },
        }),
      );
      notify(saved.id === variant.id ? t('models.saved') : t('models.versionSaved', { from: isoToRo(effectiveFrom) }));
      setEditing(false);
      await queryClient.invalidateQueries({ queryKey: modelKeys.all });
      onVersion(saved.id);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  const toggle = exclusive(async () => {
    try {
      unwrap(
        await api.PUT('/api/finance/posting-variants/{id}/active', {
          params: { path: { id: variant.id } },
          body: { id: variant.id, isActive: !variant.isActive, rowVersion: variant.rowVersion },
        }),
      );
      notify(variant.isActive ? t('models.stopped') : t('models.started'));
      await queryClient.invalidateQueries({ queryKey: modelKeys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  const remove = exclusive(async () => {
    if (!window.confirm(t('models.deleteConfirm', { name: variant.name }))) return;
    try {
      unwrap(
        await api.POST('/api/finance/posting-variants/{id}/delete', {
          params: { path: { id: variant.id } },
          body: { id: variant.id, rowVersion: variant.rowVersion },
        }),
      );
      notify(t('models.deleted'));
      await queryClient.invalidateQueries({ queryKey: modelKeys.all });
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  if (editingConditions) {
    return (
      <VariantConditions
        model={model}
        variant={variant}
        onCancel={() => setEditingConditions(false)}
        onSaved={(id) => {
          setEditingConditions(false);
          onVersion(id);
        }}
      />
    );
  }
  return (
    <>
      <p className="small">
        {t('models.conditions')}: {conditions(variant)} · {period(variant)} · {t('models.entryCount', { count: variant.entryCount })}
      </p>
      {editing ? (
        <LinesEditor lines={lines} accountKeys={model.accountKeys} onChange={setLines} />
      ) : (
        <table className="partner-list cash-list">
          <thead>
            <tr>
              <th scope="col">#</th>
              <th scope="col">{t('models.component')}</th>
              <th scope="col">{t('models.filter')}</th>
              <th scope="col">{t('manual.side')}</th>
              <th scope="col">{t('models.key')}</th>
              <th scope="col">{t('models.default')}</th>
              <th scope="col">{t('models.grouping')}</th>
              <th scope="col">{t('models.dimensions')}</th>
            </tr>
          </thead>
          <tbody>
            {lines.map((l, i) => (
              <tr key={i}>
                <td>{i + 1}</td>
                <td className="strong">
                  {l.component}
                  {l.sign === -1 ? ' (−)' : ''}
                </td>
                <td className="small">{l.filterVatCategory ?? l.filterOperationTypeCode ?? '—'}</td>
                <td>
                  <span className={l.side === 1 ? 'pill' : 'pill ok'}>{l.side === 1 ? t('entry.debit') : t('entry.credit')}</span>
                </td>
                <td>
                  <span className="mono strong" title={model.accountKeys.find((k) => k.code === l.accountKey)?.chain}>
                    {l.accountKey}
                  </span>
                </td>
                <td>
                  <span className="mono">{l.defaultAccountCode ?? '—'}</span>
                </td>
                <td className="small">{t(`models.group.${String(l.groupBy ?? 1)}` as TextKey)}</td>
                <td className="small">{dimensionsText(l.copyDimensions ?? 63)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <ErrorBanner message={error} />
      {canManage && editing && used && (
        <label className="small">
          {t('models.effectiveFrom')}
          <DateInput value={effectiveFrom} onChange={setEffectiveFrom} />
          <span className="muted"> {t('models.effectiveHint')}</span>
        </label>
      )}
      {canManage && (
        <div className="actions">
          <span className="muted small">{used ? t('models.versionHint') : t('models.editHint')}</span>
          {editing ? (
            <>
              <button
                type="button"
                className="btn"
                onClick={() => {
                  setEditing(false);
                  setLines(variant.lines.map((l) => ({ ...l })));
                }}
              >
                {t('common.cancel')}
              </button>
              <button type="button" className="btn primary" disabled={used && effectiveFrom === ''} onClick={() => void save()}>
                {t('common.save')}
              </button>
            </>
          ) : (
            <>
              <button type="button" className="btn" disabled={used} title={used ? t('models.deleteUsed') : undefined} onClick={() => void remove()}>
                <Trash2 size={14} aria-hidden="true" />
                {t('models.delete')}
              </button>
              <button type="button" className="btn" onClick={() => void toggle()}>
                {variant.isActive ? t('models.stop') : t('models.start')}
              </button>
              <button type="button" className="btn" onClick={() => setEditingConditions(true)}>
                {t('models.editConditions')}
              </button>
              <button type="button" className="btn primary" onClick={() => setEditing(true)}>
                {t('models.edit')}
              </button>
            </>
          )}
        </div>
      )}
    </>
  );
}

/**
 * Conditiile unei variante (macheta c2-03): numele, prioritatea, tipul documentului, tipul partenerului, flagurile si sfarsitul valabilitatii.
 * Varianta folosita de note primeste o versiune noua de la data aleasa (liniile se copiaza); cea nefolosita se modifica pe loc.
 */
export function VariantConditions({
  model,
  variant,
  onCancel,
  onSaved,
}: {
  readonly model: Model;
  readonly variant: Variant;
  readonly onCancel: () => void;
  readonly onSaved: (id: number) => void;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const used = variant.entryCount > 0;
  const [name, setName] = useState(variant.name);
  const [priority, setPriority] = useState(String(variant.priority));
  const [documentType, setDocumentType] = useState(variant.documentType ?? '');
  const [partnerKind, setPartnerKind] = useState(variant.partnerKind == null ? '' : String(variant.partnerKind));
  const [required, setRequired] = useState(variant.requiredFlags ?? '');
  const [forbidden, setForbidden] = useState(variant.forbiddenFlags ?? '');
  const [validTo, setValidTo] = useState(variant.validTo ?? '');
  const [effectiveFrom, setEffectiveFrom] = useState(todayIso);
  const [error, setError] = useState<string | undefined>();
  const guard = useUnsavedChanges(
    name !== variant.name ||
      priority !== String(variant.priority) ||
      documentType !== (variant.documentType ?? '') ||
      partnerKind !== (variant.partnerKind == null ? '' : String(variant.partnerKind)) ||
      required !== (variant.requiredFlags ?? '') ||
      forbidden !== (variant.forbiddenFlags ?? '') ||
      validTo !== (variant.validTo ?? ''),
  );
  const save = exclusive(async () => {
    try {
      const saved = unwrap(
        await api.PUT('/api/finance/posting-variants/{id}', {
          params: { path: { id: variant.id } },
          body: {
            id: variant.id,
            priority: Number(priority),
            name: name.trim(),
            requiredFlags: optional(required),
            forbiddenFlags: optional(forbidden),
            partnerKind: partnerKind === '' ? null : Number(partnerKind),
            documentType: optional(documentType),
            validTo: validTo === '' ? null : validTo,
            effectiveFrom: used ? effectiveFrom : null,
            rowVersion: variant.rowVersion,
          },
        }),
      );
      guard.markClean();
      notify(saved.id === variant.id ? t('models.saved') : t('models.versionSaved', { from: isoToRo(effectiveFrom) }));
      await queryClient.invalidateQueries({ queryKey: modelKeys.all });
      onSaved(saved.id);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  return (
    <div className="settings-form">
      <h3>{t('models.editConditions')}</h3>
      <label>
        {t('models.variantName')}
        <input className="cell-input wide-input" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} />
      </label>
      <label>
        {t('models.priority')}
        <input className="cell-input" inputMode="numeric" value={priority} onChange={(e) => setPriority(e.target.value)} />
      </label>
      <label>
        {t('models.documentType')}
        <input
          className="cell-input mono"
          list="posting-document-types-edit"
          value={documentType}
          maxLength={50}
          onChange={(e) => setDocumentType(e.target.value)}
        />
        <datalist id="posting-document-types-edit">
          {model.documentTypes.map((d) => (
            <option key={d.code} value={d.code}>
              {d.name}
            </option>
          ))}
        </datalist>
      </label>
      <label>
        {t('models.partnerKind')}
        <select className="cell-input" value={partnerKind} onChange={(e) => setPartnerKind(e.target.value)}>
          <option value="">{t('models.anyPartner')}</option>
          {[1, 2, 3, 4].map((k) => (
            <option key={k} value={k}>
              {t(`roles.kind.${String(k)}` as TextKey)}
            </option>
          ))}
        </select>
      </label>
      <label>
        {t('models.requiredFlags')}
        <input className="cell-input" value={required} maxLength={200} onChange={(e) => setRequired(e.target.value)} />
      </label>
      <label>
        {t('models.forbiddenFlags')}
        <input className="cell-input" value={forbidden} maxLength={200} onChange={(e) => setForbidden(e.target.value)} />
      </label>
      <label>
        {t('models.validTo')}
        <DateInput value={validTo} onChange={setValidTo} />
      </label>
      {used && (
        <label>
          {t('models.effectiveFrom')}
          <DateInput value={effectiveFrom} onChange={setEffectiveFrom} />
        </label>
      )}
      <p className="muted small">{used ? t('models.versionHint') : t('models.editHint')}</p>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={name.trim() === '' || !/^\d{1,3}$/.test(priority.trim()) || Number(priority) < 1 || (used && effectiveFrom === '')}
          onClick={() => void save()}
        >
          {t('common.save')}
        </button>
      </div>
    </div>
  );
}

/** Editorul liniilor unei variante: componenta, partea, cheia de cont, contul implicit si textul liniei; linii adaugate sau sterse. */
function LinesEditor({
  lines,
  accountKeys,
  onChange,
}: {
  readonly lines: readonly LineInput[];
  readonly accountKeys: readonly AccountKey[];
  readonly onChange: (lines: LineInput[]) => void;
}) {
  const update = (index: number, change: Partial<LineInput>) => onChange(lines.map((l, i) => (i === index ? { ...l, ...change } : l)));
  return (
    <>
      <datalist id="posting-components">
        {commonComponents.map((c) => (
          <option key={c} value={c} />
        ))}
      </datalist>
      <table className="partner-list cash-list">
        <thead>
          <tr>
            <th scope="col">#</th>
            <th scope="col">{t('models.component')}</th>
            <th scope="col">{t('manual.side')}</th>
            <th scope="col">{t('models.key')}</th>
            <th scope="col">{t('models.default')}</th>
            <th scope="col">{t('models.description')}</th>
            <th scope="col">
              <span className="sr-only">{t('models.removeLine')}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l, i) => (
            <tr key={i}>
              <td>{i + 1}</td>
              <td>
                <input
                  className="cell-input"
                  list="posting-components"
                  aria-label={t('models.component')}
                  value={l.component}
                  maxLength={40}
                  onChange={(e) => update(i, { component: e.target.value })}
                />
              </td>
              <td>
                <select className="cell-input" aria-label={t('manual.side')} value={l.side} onChange={(e) => update(i, { side: Number(e.target.value) })}>
                  <option value={1}>{t('entry.debit')}</option>
                  <option value={2}>{t('entry.credit')}</option>
                </select>
              </td>
              <td>
                <select className="cell-input" aria-label={t('models.key')} value={l.accountKey} onChange={(e) => update(i, { accountKey: e.target.value })}>
                  {accountKeys.map((k) => (
                    <option key={k.code} value={k.code} title={k.chain}>
                      {k.code} · {k.name}
                    </option>
                  ))}
                </select>
              </td>
              <td>
                <input
                  className="cell-input mono"
                  aria-label={t('models.default')}
                  value={l.defaultAccountCode ?? ''}
                  maxLength={20}
                  onChange={(e) => update(i, { defaultAccountCode: e.target.value })}
                />
              </td>
              <td>
                <input
                  className="cell-input"
                  aria-label={t('models.description')}
                  value={l.descriptionTemplate ?? ''}
                  maxLength={200}
                  onChange={(e) => update(i, { descriptionTemplate: optional(e.target.value) })}
                />
              </td>
              <td>
                <button
                  type="button"
                  className="btn"
                  title={t('models.removeLine')}
                  aria-label={t('models.removeLine')}
                  disabled={lines.length <= 1}
                  onClick={() => onChange(lines.filter((_, j) => j !== i))}
                >
                  <Trash2 size={14} aria-hidden="true" />
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <div className="actions">
        <button type="button" className="btn" onClick={() => onChange([...lines, newLine(1)])}>
          <Plus size={14} aria-hidden="true" />
          {t('models.addLine')}
        </button>
        <span className="muted small">{t('models.linesHint')}</span>
      </div>
    </>
  );
}

/**
 * Varianta noua a unui model (C2 3.2): numele, prioritatea (mai mica = incercata prima), conditiile (tipul documentului, tipul partenerului,
 * flaguri cerute sau excluse), data de la care se aplica si liniile, copiate din varianta aleasa.
 */
export function NewVariant({
  model,
  from,
  onCancel,
  onCreated,
}: {
  readonly model: Model;
  readonly from: Variant | undefined;
  readonly onCancel: () => void;
  readonly onCreated: (id: number) => void;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [name, setName] = useState('');
  const [priority, setPriority] = useState('10');
  const [documentType, setDocumentType] = useState('');
  const [partnerKind, setPartnerKind] = useState('');
  const [required, setRequired] = useState('');
  const [forbidden, setForbidden] = useState('');
  const [validFrom, setValidFrom] = useState(todayIso);
  const [lines, setLines] = useState<LineInput[]>(() => startingLines(from?.lines));
  const [initialLines] = useState(() => JSON.stringify(lines));
  const [error, setError] = useState<string | undefined>();
  const guard = useUnsavedChanges(
    name !== '' ||
      priority !== '10' ||
      documentType !== '' ||
      partnerKind !== '' ||
      required !== '' ||
      forbidden !== '' ||
      JSON.stringify(lines) !== initialLines,
  );
  const taken = model.variants.some((v) => String(v.priority) === priority.trim() && v.validFrom === validFrom);
  const save = exclusive(async () => {
    const problem = linesProblem(lines);
    setError(problem === undefined ? undefined : t(problem));
    if (problem !== undefined) return;
    try {
      const id = unwrap(
        await api.POST('/api/finance/posting-models/{id}/variants', {
          params: { path: { id: model.id } },
          body: {
            modelId: model.id,
            priority: Number(priority),
            name: name.trim(),
            requiredFlags: optional(required),
            forbiddenFlags: optional(forbidden),
            partnerKind: partnerKind === '' ? null : Number(partnerKind),
            documentType: optional(documentType),
            validFrom,
            validTo: null,
            lines: cleanLines(lines),
          },
        }),
      );
      guard.markClean();
      notify(t('models.variantCreated'));
      await queryClient.invalidateQueries({ queryKey: modelKeys.all });
      onCreated(id);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  return (
    <div className="settings-form">
      <h3>{t('models.newVariant')}</h3>
      <p className="muted small">{t('models.newVariantHint')}</p>
      <label>
        {t('models.variantName')}
        <input
          className="cell-input wide-input"
          value={name}
          maxLength={200}
          placeholder={t('models.variantNameExample')}
          onChange={(e) => setName(e.target.value)}
        />
      </label>
      <label>
        {t('models.priority')}
        <input className="cell-input" inputMode="numeric" value={priority} onChange={(e) => setPriority(e.target.value)} />
      </label>
      <label>
        {t('models.documentType')}
        <input
          className="cell-input mono"
          list="posting-document-types"
          value={documentType}
          maxLength={50}
          placeholder="Finance.Receipt"
          onChange={(e) => setDocumentType(e.target.value)}
        />
        <datalist id="posting-document-types">
          {model.documentTypes.map((d) => (
            <option key={d.code} value={d.code}>
              {d.name}
            </option>
          ))}
        </datalist>
      </label>
      <label>
        {t('models.partnerKind')}
        <select className="cell-input" value={partnerKind} onChange={(e) => setPartnerKind(e.target.value)}>
          <option value="">{t('models.anyPartner')}</option>
          {[1, 2, 3, 4].map((k) => (
            <option key={k} value={k}>
              {t(`roles.kind.${String(k)}` as TextKey)}
            </option>
          ))}
        </select>
      </label>
      <label>
        {t('models.requiredFlags')}
        <input className="cell-input" value={required} maxLength={200} onChange={(e) => setRequired(e.target.value)} />
      </label>
      <label>
        {t('models.forbiddenFlags')}
        <input className="cell-input" value={forbidden} maxLength={200} onChange={(e) => setForbidden(e.target.value)} />
      </label>
      <label>
        {t('models.validFrom')}
        <DateInput value={validFrom} onChange={setValidFrom} />
      </label>
      {taken && <p className="muted small">{t('models.priorityTaken')}</p>}
      <LinesEditor lines={lines} accountKeys={model.accountKeys} onChange={setLines} />
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={name.trim() === '' || !/^\d{1,3}$/.test(priority.trim()) || Number(priority) < 1 || validFrom === '' || taken}
          onClick={() => void save()}
        >
          {t('models.createVariant')}
        </button>
      </div>
    </div>
  );
}

/**
 * Model nou pentru un tip de eveniment fara model (C2 3.2: un model pe tip de eveniment), in unul din jurnalele livrate, cu prima varianta
 * (fara conditii) si liniile ei. Cheile de cont sunt comune; le citeste din fisa unui model existent.
 */
export function NewModel({
  templateId,
  onCancel,
  onCreated,
}: {
  readonly templateId: number | undefined;
  readonly onCancel: () => void;
  readonly onCreated: (id: number) => void;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const template = useQuery({
    queryKey: [...modelKeys.all, templateId ?? 0],
    enabled: templateId !== undefined,
    queryFn: async () => unwrap(await api.GET('/api/finance/posting-models/{id}', { params: { path: { id: templateId ?? 0 } } })),
  });
  const journals = useQuery({ queryKey: ['finance', 'journals'], queryFn: async () => unwrap(await api.GET('/api/finance/journals')) });
  const shipped = (journals.data ?? []).filter((j) => j.companyId === null && j.isActive);
  const [eventType, setEventType] = useState('');
  const [name, setName] = useState('');
  const [journalCode, setJournalCode] = useState('');
  const [variantName, setVariantName] = useState(() => t('models.standard'));
  const [lines, setLines] = useState<LineInput[]>(() => startingLines(undefined));
  const [initialLines] = useState(() => JSON.stringify(lines));
  const [error, setError] = useState<string | undefined>();
  const guard = useUnsavedChanges(
    eventType !== '' || name !== '' || journalCode !== '' || variantName !== t('models.standard') || JSON.stringify(lines) !== initialLines,
  );
  const journal = journalCode === '' ? (shipped[0]?.code ?? '') : journalCode;
  const save = exclusive(async () => {
    const problem = linesProblem(lines);
    setError(problem === undefined ? undefined : t(problem));
    if (problem !== undefined) return;
    try {
      const id = unwrap(
        await api.POST('/api/finance/posting-models', {
          body: { eventType: eventType.trim(), name: name.trim(), journalCode: journal, variantName: variantName.trim(), lines: cleanLines(lines) },
        }),
      );
      guard.markClean();
      notify(t('models.modelCreated'));
      await queryClient.invalidateQueries({ queryKey: modelKeys.all });
      onCreated(id);
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t('common.notSaved'));
    }
  });
  return (
    <section className="card settings-form" aria-label={t('models.newModel')}>
      <h2>{t('models.newModel')}</h2>
      <p className="muted small">{t('models.newModelHint')}</p>
      <label>
        {t('models.eventType')}
        <input className="cell-input mono" value={eventType} maxLength={80} placeholder="IncasareInregistrata" onChange={(e) => setEventType(e.target.value)} />
      </label>
      <label>
        {t('models.modelName')}
        <input className="cell-input wide-input" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} />
      </label>
      <label>
        {t('models.journalPick')}
        <select className="cell-input" value={journal} onChange={(e) => setJournalCode(e.target.value)}>
          {shipped.map((j) => (
            <option key={j.id} value={j.code}>
              {j.code} · {j.name}
            </option>
          ))}
        </select>
      </label>
      <label>
        {t('models.variantName')}
        <input className="cell-input" value={variantName} maxLength={200} onChange={(e) => setVariantName(e.target.value)} />
      </label>
      {template.isError && <LoadError message={template.error.message} onRetry={() => void template.refetch()} />}
      {journals.isError && <LoadError message={journals.error.message} onRetry={() => void journals.refetch()} />}
      <LinesEditor lines={lines} accountKeys={template.data?.accountKeys ?? []} onChange={setLines} />
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" onClick={onCancel}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn primary"
          disabled={!/^[A-Z][A-Za-z0-9]+$/.test(eventType.trim()) || name.trim() === '' || journal === '' || variantName.trim() === ''}
          onClick={() => void save()}
        >
          {t('models.createModel')}
        </button>
      </div>
    </section>
  );
}

function Simulation() {
  const [entryId, setEntryId] = useState('');
  const [run, setRun] = useState<number | undefined>();
  const result = useQuery({
    queryKey: ['finance', 'posting-simulation', run ?? 0],
    enabled: run !== undefined,
    retry: false,
    queryFn: async () => unwrap(await api.GET('/api/finance/journal-entries/{id}/simulation', { params: { path: { id: run ?? 0 } } })),
  });
  const r = result.data;
  return (
    <div className="settings-form simulator">
      <h3>{t('models.simulation')}</h3>
      <div className="row-between">
        <label>
          {t('models.entryId')}
          <input className="cell-input" inputMode="numeric" value={entryId} onChange={(e) => setEntryId(e.target.value)} />
        </label>
        <button type="button" className="btn" disabled={!/^\d+$/.test(entryId)} onClick={() => setRun(Number(entryId))}>
          {t('models.simulate')}
        </button>
      </div>
      <p className="muted small">{t('models.simulationHint')}</p>
      <ErrorBanner message={result.isError ? result.error.message : r?.failure != null ? (r.details ?? '') : undefined} />
      {r !== undefined && r.failure == null && (
        <table className="partner-list cash-list">
          <tbody>
            {r.lines.map((l, i) => {
              const from = resolvedFromKey(l.resolvedFrom);
              return (
                <tr key={i}>
                  <td className="mono strong">{l.accountCode}</td>
                  <td className="num">{l.side === 1 ? formatAmount(l.amountRon) : ''}</td>
                  <td className="num">{l.side === 2 ? formatAmount(l.amountRon) : ''}</td>
                  <td className="small">{from === undefined ? '' : t(from)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </div>
  );
}
