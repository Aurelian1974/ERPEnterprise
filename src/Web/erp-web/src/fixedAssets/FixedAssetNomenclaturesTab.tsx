import { useMemo, useState } from 'react';
import type { CurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { t, type TextKey } from '../i18n';
import { LabelFormatForm, SeriesForm, blankLabelFormat, blankSeries, type InventoryNumberSeries, type LabelFormat } from './LabelSettingsForms';
import { fixedAssetApi, fixedAssetKeys, useFixedAssetNomenclatures, type NomenclatureItem } from './fixedAssetsApi';
import { unsavedChanges } from '../components/UnsavedChanges';
import { openRecord } from '../components/openRecord';
import { useDraftGuard } from '../components/useDraftGuard';
import { useServerAction } from '../components/useServerAction';

/** Nomenclatoarele editabile (M1 3.10), in ordinea ecranului m1-06. */
/** CUSTODY = gestiunile de mijloace fixe ale firmei (M4.1b): codul e segmentul analiticului 21x/28xx/29x. */
export const NOMENCLATURE_KINDS = ['MODE', 'REASON', 'CONDITION', 'CUSTODY'] as const;
type Kind = (typeof NOMENCLATURE_KINDS)[number];
type Section = Kind | 'LABEL' | 'SERIES';

const REASON_KINDS = [1, 2, 3, 4, 5, 6, 7] as const;
const CODE = /^[A-Za-z0-9_.-]{1,20}$/;

/** Erorile formularului unei valori (aceleasi reguli ca validatorul serverului). */
export function nomenclatureErrors(item: NomenclatureItem): Partial<Record<'code' | 'name' | 'reasonKind', TextKey>> {
  return {
    ...(CODE.test(item.code.trim()) ? {} : { code: 'fa.nom.codeInvalid' as const }),
    ...(item.name.trim() === '' || item.name.length > 100 ? { name: 'fa.nom.nameRequired' as const } : {}),
    ...(item.kind === 'REASON' && item.reasonKind == null ? { reasonKind: 'fa.nom.reasonKindRequired' as const } : {}),
  };
}

const blank = (kind: Kind, reasonKind: number | null): NomenclatureItem => ({
  id: null,
  kind,
  code: '',
  name: '',
  reasonKind: kind === 'REASON' ? (reasonKind ?? 1) : null,
  intakeBehavior: null,
  flag: false,
  isSystem: false,
  isActive: true,
  rowVersion: null,
});

/** Configurare › Nomenclatoare › Mijloace fixe (02.15 M1 3.10; macheta m1-06): moduri de obtinere, motive pe tipuri, stari fizice, etichete, serii. */
export function FixedAssetNomenclaturesTab({ user }: { readonly user: CurrentUser }) {
  const data = useFixedAssetNomenclatures();
  const canSave = user.permissions.includes('FixedAssets.Nomenclature.Manage');
  const [section, setSection] = useState<Section>('MODE');
  const [reasonKind, setReasonKind] = useState<number>(1);
  const [editing, setEditing] = useState<NomenclatureItem | undefined>();
  const [editingFormat, setEditingFormat] = useState<LabelFormat | undefined>();
  const [editingSeries, setEditingSeries] = useState<InventoryNumberSeries | undefined>();

  const items = useMemo(
    () => (data.data?.items ?? []).filter((i) => i.kind === section && (section !== 'REASON' || i.reasonKind === reasonKind)),
    [data.data, section, reasonKind],
  );

  if (data.data === undefined) {
    return data.isError ? (
      <LoadError message={data.error.message} onRetry={() => void data.refetch()} />
    ) : (
      <p className="muted" role="status">
        {t('app.loading')}
      </p>
    );
  }

  const pick = (next: Section) => {
    if (next === section) return;
    unsavedChanges.whenDiscarded(() => {
      setSection(next);
      setEditing(undefined);
      setEditingFormat(undefined);
      setEditingSeries(undefined);
    }, 'form');
  };

  return (
    <section className="card fa-nomenclatures">
      <h2>{t('fa.nom.title')}</h2>
      <p className="muted small">{t('fa.nom.subtitle')}</p>
      <div className="seg" role="tablist" aria-label={t('fa.nom.title')}>
        {([...NOMENCLATURE_KINDS, 'LABEL', 'SERIES'] as const).map((s) => (
          <button key={s} type="button" role="tab" aria-selected={section === s} className={section === s ? 'on' : undefined} onClick={() => pick(s)}>
            {t(`fa.nom.section.${s}` as TextKey)}
          </button>
        ))}
      </div>

      {section === 'REASON' && (
        <label className="stacked">
          {t('fa.nom.reasonKind')}
          <select
            className="cell-input"
            value={reasonKind}
            onChange={(e) => {
              const next = Number(e.target.value);
              unsavedChanges.whenDiscarded(() => {
                setReasonKind(next);
                setEditing(undefined);
              }, 'form');
            }}
          >
            {REASON_KINDS.map((k) => (
              <option key={k} value={k}>
                {t(`fa.reasonKind.${k}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
      )}

      {section === 'LABEL' && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.nom.code')}</th>
              <th scope="col">{t('fa.nom.name')}</th>
              <th scope="col">{t('fa.nom.symbology')}</th>
              <th scope="col" className="num">
                {t('fa.nom.size')}
              </th>
              <th scope="col">{t('fa.nom.fields')}</th>
              <th scope="col">{t('fa.nom.status')}</th>
              {canSave && (
                <th scope="col">
                  <span className="sr-only">{t('common.edit')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {data.data.labelFormats.map((l) => (
              <tr key={l.id}>
                <td>
                  {l.code}
                  {l.isSystem && <span className="pill">{t('fa.nom.system')}</span>}
                </td>
                <td>{l.name}</td>
                <td>{l.symbology}</td>
                <td className="num">{`${Number(l.widthMm).toLocaleString('ro-RO')} × ${Number(l.heightMm).toLocaleString('ro-RO')} mm`}</td>
                <td className="muted small">{l.fields}</td>
                <td>{t(l.isActive ? 'common.active' : 'common.inactive')}</td>
                {canSave && (
                  <td>
                    <button type="button" className="link-button" onClick={() => openRecord(editingFormat, l, setEditingFormat)}>
                      {t('common.edit')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {section === 'LABEL' &&
        canSave &&
        (editingFormat === undefined ? (
          <div className="actions">
            <button type="button" className="btn" onClick={() => setEditingFormat(blankLabelFormat())}>
              {t('fa.lbl.addFormat')}
            </button>
          </div>
        ) : (
          <LabelFormatForm key={`${editingFormat.id}-${editingFormat.rowVersion ?? ''}`} initial={editingFormat} onDone={() => setEditingFormat(undefined)} />
        ))}

      {section === 'SERIES' && (
        <table className="simple">
          <thead>
            <tr>
              <th scope="col">{t('fa.nom.seriesKind')}</th>
              <th scope="col">{t('fa.nom.prefix')}</th>
              <th scope="col">{t('fa.nom.nextNumber')}</th>
              <th scope="col">{t('fa.nom.status')}</th>
              {canSave && (
                <th scope="col">
                  <span className="sr-only">{t('common.edit')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {data.data.inventoryNumberSeries.map((s) => (
              <tr key={s.id}>
                <td>
                  {t(`fa.seriesKind.${s.kind}` as TextKey)}
                  {s.isDefault && <span className="pill ok">{t('fa.nom.default')}</span>}
                </td>
                <td>{s.prefix}</td>
                <td className="mono">{`${s.prefix} ${String(s.nextNumber).padStart(s.padding, '0')}`}</td>
                <td>{t(s.isActive ? 'common.active' : 'common.inactive')}</td>
                {canSave && (
                  <td>
                    <button type="button" className="link-button" onClick={() => openRecord(editingSeries, s, setEditingSeries)}>
                      {t('common.edit')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {section === 'SERIES' &&
        canSave &&
        (editingSeries === undefined ? (
          <div className="actions">
            <button type="button" className="btn" onClick={() => setEditingSeries(blankSeries(1))}>
              {t('fa.lbl.addSeries')}
            </button>
          </div>
        ) : (
          <SeriesForm key={`${editingSeries.id}-${editingSeries.rowVersion ?? ''}`} initial={editingSeries} onDone={() => setEditingSeries(undefined)} />
        ))}

      {(section === 'MODE' || section === 'REASON' || section === 'CONDITION' || section === 'CUSTODY') && (
        <>
          <table className="simple">
            <thead>
              <tr>
                <th scope="col">{t('fa.nom.code')}</th>
                <th scope="col">{t('fa.nom.name')}</th>
                {section === 'MODE' && <th scope="col">{t('fa.nom.intakeBehavior')}</th>}
                {section !== 'MODE' && section !== 'CUSTODY' && (
                  <th scope="col">{t(section === 'REASON' ? 'fa.nom.requiresAttachment' : 'fa.nom.suggestsImpairment')}</th>
                )}
                <th scope="col">{t('fa.nom.status')}</th>
                {canSave && (
                  <th scope="col">
                    <span className="sr-only">{t('common.edit')}</span>
                  </th>
                )}
              </tr>
            </thead>
            <tbody>
              {items.map((i) => (
                <tr key={i.id} aria-current={editing?.id === i.id}>
                  <td className="mono">
                    {i.code}
                    {i.isSystem && <span className="pill">{t('fa.nom.system')}</span>}
                  </td>
                  <td>{i.name}</td>
                  {section === 'MODE' && <td className="muted small">{i.intakeBehavior ?? '—'}</td>}
                  {section !== 'MODE' && section !== 'CUSTODY' && <td>{t(i.flag ? 'common.yes' : 'common.no')}</td>}
                  <td>{t(i.isActive ? 'common.active' : 'common.inactive')}</td>
                  {canSave && (
                    <td>
                      <button type="button" className="link-button" onClick={() => openRecord(editing, i, setEditing)}>
                        {t('common.edit')}
                      </button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
          {items.length === 0 && <p className="muted">{t('fa.nom.empty')}</p>}
          {canSave && editing === undefined && (
            <div className="actions">
              <button type="button" className="btn" onClick={() => setEditing(blank(section, reasonKind))}>
                {t('fa.nom.add')}
              </button>
            </div>
          )}
          {canSave && editing !== undefined && (
            <NomenclatureForm
              key={`${editing.kind}-${editing.id ?? 'new'}-${editing.reasonKind ?? 0}-${editing.rowVersion ?? ''}`}
              initial={editing}
              onDone={() => setEditing(undefined)}
            />
          )}
        </>
      )}
    </section>
  );
}

function NomenclatureForm({ initial, onDone }: { readonly initial: NomenclatureItem; readonly onDone: () => void }) {
  const [draft, setDraft] = useState(initial);
  const { busy: saving, error, run } = useServerAction(fixedAssetKeys.nomenclatures);
  useDraftGuard(draft);
  const errors = nomenclatureErrors(draft);
  const invalid = Object.keys(errors).length > 0;
  const set = (patch: Partial<NomenclatureItem>) => setDraft({ ...draft, ...patch });

  const save = () => run(() => fixedAssetApi.saveNomenclature({ ...draft, code: draft.code.trim(), name: draft.name.trim() }), 'fa.nom.saved', onDone);

  const flagLabel: TextKey = draft.kind === 'REASON' ? 'fa.nom.requiresAttachment' : 'fa.nom.suggestsImpairment';
  return (
    <fieldset className="inline-form">
      <legend>{t(initial.id == null ? 'fa.nom.new' : 'fa.nom.editTitle')}</legend>
      {/* Valorile livrate isi pastreaza codul (M1 3.10): se schimba doar denumirea si starea. */}
      <label className="stacked">
        {t('fa.nom.code')}
        <input
          className="cell-input mono"
          value={draft.code}
          maxLength={20}
          disabled={initial.isSystem}
          aria-invalid={errors.code !== undefined}
          onChange={(e) => set({ code: e.target.value })}
        />
        {errors.code !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.code)}
          </span>
        )}
      </label>
      <label className="stacked grow">
        {t('fa.nom.name')}
        <input
          className="cell-input"
          value={draft.name}
          maxLength={100}
          aria-invalid={errors.name !== undefined}
          onChange={(e) => set({ name: e.target.value })}
        />
        {errors.name !== undefined && (
          <span className="field-error" role="alert">
            {t(errors.name)}
          </span>
        )}
      </label>
      {draft.kind === 'MODE' && (
        <label className="stacked">
          {t('fa.nom.intakeBehavior')}
          <input
            className="cell-input"
            value={draft.intakeBehavior ?? ''}
            maxLength={60}
            disabled={initial.isSystem}
            onChange={(e) => set({ intakeBehavior: e.target.value === '' ? null : e.target.value })}
          />
        </label>
      )}
      {draft.kind !== 'MODE' && draft.kind !== 'CUSTODY' && (
        <label className="check inline">
          <input type="checkbox" checked={draft.flag} onChange={(e) => set({ flag: e.target.checked })} />
          {t(flagLabel)}
        </label>
      )}
      <label className="check inline">
        <input type="checkbox" checked={draft.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        {t('common.active')}
      </label>
      <ErrorBanner message={error} />
      <div className="actions">
        <button type="button" className="btn" disabled={saving} onClick={onDone}>
          {t('common.cancel')}
        </button>
        <button type="button" className="btn primary" disabled={saving || invalid} onClick={() => void save()}>
          {t('common.save')}
        </button>
      </div>
    </fieldset>
  );
}
