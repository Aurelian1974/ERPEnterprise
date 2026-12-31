import { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { isRefusal, problemMessage } from '../api/problem';
import { useCurrentUser } from '../api/session';
import { ErrorBanner } from '../components/Field';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { openRecord } from '../components/openRecord';
import { t, type TextKey } from '../i18n';
import { money } from './DocumentParts';
import { fixedAssetApi, fixedAssetKeys, useDepreciationPreview, useDepreciationProfiles, type DepreciationProfile } from './fixedAssetsApi';
import { useExclusive } from '../components/useExclusive';
import { decimalForApi, typedNumber } from '../format/typedNumber';

const METHODS = [1, 2, 3, 4, 5] as const;
const BOOKS = [
  [1, 'fa.book.BOOK'],
  [2, 'fa.book.TAX'],
  [4, 'fa.book.IFRS'],
] as const;

/** Formularul profilului: valorile text ale campurilor numerice raman text pana la trimitere. */
export interface ProfileDraft {
  readonly profile: DepreciationProfile;
  readonly pct: string;
  readonly life: string;
}

export const draftOf = (p: DepreciationProfile): ProfileDraft => ({
  profile: p,
  pct: p.acceleratedFirstYearPct == null ? '' : p.acceleratedFirstYearPct.replace('.', ','),
  life: p.defaultLifeMonths == null ? '' : String(p.defaultLifeMonths),
});

/** Copia unui profil (livrat sau propriu), ca profil nou al firmei. */
export const copyOf = (p: DepreciationProfile): DepreciationProfile => ({
  ...p,
  id: null,
  code: `${p.code}-2`.slice(0, 20),
  isSystem: false,
  rowVersion: null,
});

const COEFFICIENTS = /^(\d+(\.\d+)?-(\d+(\.\d+)?)?:\d+(\.\d+)?)(;\d+(\.\d+)?-(\d+(\.\d+)?)?:\d+(\.\d+)?)*$/;

/** Erorile formularului (aceleasi reguli ca validatorul serverului, pentru semnalarea pe camp). */
export function profileErrors(d: ProfileDraft): Partial<Record<'code' | 'name' | 'coefficients' | 'pct' | 'units' | 'books' | 'start' | 'life', TextKey>> {
  const p = d.profile;
  const pct = typedNumber(d.pct);
  return {
    ...(/^[A-Za-z0-9_.-]{1,20}$/.test(p.code.trim()) ? {} : { code: 'fa.prof.codeInvalid' as const }),
    ...(p.name.trim() === '' ? { name: 'fa.prof.nameRequired' as const } : {}),
    ...(p.method === 2 && !COEFFICIENTS.test((p.degressiveCoefficients ?? '').replace(/\s/g, ''))
      ? { coefficients: 'fa.prof.coefficientsInvalid' as const }
      : {}),
    ...(p.method === 3 && !(pct > 0 && pct <= 65) ? { pct: 'fa.prof.pctInvalid' as const } : {}),
    // Peste 50 %: metoda superaccelerată (Codul fiscal art. 28 alin. (8^1)), numai pe regimul fiscal.
    ...(p.method === 3 && pct > 50 && pct <= 65 && p.allowedBooks !== 2 ? { pct: 'fa.prof.superTaxOnly' as const } : {}),
    ...(p.method === 4 && (p.unitsBasis ?? '').trim() === '' ? { units: 'fa.prof.unitsRequired' as const } : {}),
    ...(p.allowedBooks === 0 ? { books: 'fa.prof.booksRequired' as const } : {}),
    ...(p.method === 4 && (p.allowedBooks & 2) !== 0 ? { books: 'fa.prof.unitsNotTax' as const } : {}),
    ...(p.startConvention === 3 && p.allowedBooks !== 4 ? { start: 'fa.prof.halfMonthIfrs' as const } : {}),
    ...(d.life !== '' && !/^\d{1,4}$/.test(d.life) ? { life: 'fa.prof.lifeInvalid' as const } : {}),
  };
}

const newProfile = (): DepreciationProfile => ({
  id: null,
  code: '',
  name: '',
  method: 1,
  degressiveCoefficients: null,
  acceleratedFirstYearPct: null,
  switchToLinear: true,
  startConvention: 1,
  stopConvention: 1,
  roundingMode: 1,
  unitsBasis: null,
  allowedBooks: 3,
  defaultLifeMonths: null,
  isSystem: false,
  isActive: true,
  rowVersion: null,
});

/** Mijloace fixe › Clasificare › Profiluri de amortizare (02.15 M1 3.6; macheta m1-04): profilurile livrate si proprii, cu previzualizarea planului. */
export function DepreciationProfilesPage() {
  const profiles = useDepreciationProfiles();
  const user = useCurrentUser();
  const canSave = user.data?.permissions.includes('FixedAssets.Configuration.Manage') === true;
  const [current, setCurrent] = useState<DepreciationProfile | undefined>();
  const list = profiles.data ?? [];

  return (
    <div className="page wide fa-page">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.classification')} › {t('menu.faProfiles')}
      </div>
      <div className="head">
        <h1>{t('menu.faProfiles')}</h1>
        {canSave && (
          <button type="button" className="btn primary" onClick={() => openRecord(current, newProfile(), setCurrent)}>
            {t('fa.prof.new')}
          </button>
        )}
      </div>
      <div className="sub2">{t('fa.prof.subtitle')}</div>
      {profiles.isError && <LoadError message={profiles.error.message} onRetry={() => void profiles.refetch()} />}
      <div className="split">
        <section className="card list-card" aria-label={t('menu.faProfiles')}>
          {profiles.data === undefined && !profiles.isError && (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )}
          <table className="simple pick-list">
            <thead>
              <tr>
                <th scope="col">{t('fa.prof.profile')}</th>
                <th scope="col">{t('fa.prof.method')}</th>
                <th scope="col">{t('fa.prof.books')}</th>
              </tr>
            </thead>
            <tbody>
              {list.map((p) => (
                <tr key={p.id}>
                  <td>
                    <button type="button" className="link-button" aria-current={p.id === current?.id} onClick={() => openRecord(current, p, setCurrent)}>
                      <span className="mono">{p.code}</span>
                    </button>
                    {p.isSystem && <span className="pill">{t('fa.nom.system')}</span>}
                    {!p.isActive && <span className="pill bad">{t('common.inactive')}</span>}
                    <div className="muted small">{p.name}</div>
                  </td>
                  <td>{t(`fa.method.${p.method}` as TextKey)}</td>
                  <td>
                    {BOOKS.filter(([bit]) => (p.allowedBooks & bit) !== 0)
                      .map(([, label]) => t(label))
                      .join(', ')}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        <section className="card">
          {current === undefined ? (
            <p className="muted">{t('fa.prof.pick')}</p>
          ) : (
            <ProfileForm
              key={`${current.id ?? 'new'}-${current.code}-${current.rowVersion ?? ''}`}
              initial={current}
              canSave={canSave}
              onSaved={setCurrent}
              onCopy={(p) => openRecord(current, copyOf(p), setCurrent)}
            />
          )}
        </section>
      </div>
    </div>
  );
}

function ProfileForm({
  initial,
  canSave,
  onSaved,
  onCopy,
}: {
  readonly initial: DepreciationProfile;
  readonly canSave: boolean;
  readonly onSaved: (p: DepreciationProfile) => void;
  readonly onCopy: (p: DepreciationProfile) => void;
}) {
  const exclusive = useExclusive();
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [draft, setDraft] = useState<ProfileDraft>(() => draftOf(initial));
  const [error, setError] = useState<string | undefined>();
  const [saving, setSaving] = useState(false);
  // Profilurile livrate sunt doar citire (decizia 8): se copiaza si se modifica copia.
  const readOnly = !canSave || initial.isSystem;
  const errors = profileErrors(draft);
  const invalid = Object.keys(errors).length > 0;
  const dirty = JSON.stringify(draft) !== JSON.stringify(draftOf(initial));
  useUnsavedChanges(dirty && !readOnly);
  const p = draft.profile;
  const set = (patch: Partial<DepreciationProfile>) => setDraft({ ...draft, profile: { ...p, ...patch } });

  const save = exclusive(async () => {
    setError(undefined);
    setSaving(true);
    try {
      const body: DepreciationProfile = {
        ...p,
        code: p.code.trim(),
        name: p.name.trim(),
        acceleratedFirstYearPct: p.method === 3 ? decimalForApi(draft.pct) : null,
        defaultLifeMonths: draft.life === '' ? null : Number(draft.life),
        degressiveCoefficients: p.method === 2 ? (p.degressiveCoefficients ?? '').replace(/\s/g, '') : null,
      };
      const saved = await fixedAssetApi.saveProfile(body);
      await queryClient.invalidateQueries({ queryKey: fixedAssetKeys.profiles });
      notify(t('fa.prof.saved'));
      onSaved({ ...body, id: saved.id, rowVersion: saved.rowVersion });
    } catch (e) {
      setError(problemMessage(e));
    } finally {
      setSaving(false);
    }
  });

  const fieldError = (key: keyof ReturnType<typeof profileErrors>) =>
    errors[key] !== undefined && (
      <span className="field-error" role="alert">
        {t(errors[key])}
      </span>
    );

  return (
    <>
      <div className="head">
        <h2>
          {initial.id == null ? (
            t('fa.prof.newTitle')
          ) : (
            <>
              <span className="mono">{initial.code}</span> {initial.name}
            </>
          )}
        </h2>
        {canSave && initial.id != null && (
          <button type="button" className="btn" onClick={() => onCopy(initial)}>
            {t('fa.prof.copy')}
          </button>
        )}
      </div>
      {initial.isSystem && <p className="muted small">{t('fa.prof.systemReadOnly')}</p>}
      <fieldset disabled={readOnly} className="cols2">
        <label className="stacked">
          {t('fa.nom.code')}
          <input
            className="cell-input mono"
            value={p.code}
            maxLength={20}
            aria-invalid={errors.code !== undefined}
            onChange={(e) => set({ code: e.target.value })}
          />
          {fieldError('code')}
        </label>
        <label className="stacked">
          {t('fa.nom.name')}
          <input
            className="cell-input"
            value={p.name}
            maxLength={100}
            aria-invalid={errors.name !== undefined}
            onChange={(e) => set({ name: e.target.value })}
          />
          {fieldError('name')}
        </label>
        <label className="stacked">
          {t('fa.prof.method')}
          <select className="cell-input" value={p.method} onChange={(e) => set({ method: Number(e.target.value) })}>
            {METHODS.map((m) => (
              <option key={m} value={m}>
                {t(`fa.method.${m}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        {p.method === 2 && (
          <label className="stacked">
            {t('fa.prof.coefficients')}
            <input
              className="cell-input mono"
              value={p.degressiveCoefficients ?? ''}
              aria-invalid={errors.coefficients !== undefined}
              onChange={(e) => set({ degressiveCoefficients: e.target.value })}
            />
            <span className="muted small">{t('fa.prof.coefficientsHelp')}</span>
            {fieldError('coefficients')}
          </label>
        )}
        {p.method === 2 && (
          <label className="check inline">
            <input type="checkbox" checked={p.switchToLinear} onChange={(e) => set({ switchToLinear: e.target.checked })} />
            {t('fa.prof.switchToLinear')}
          </label>
        )}
        {p.method === 3 && (
          <label className="stacked">
            {t('fa.prof.firstYearPct')}
            <span className="with-unit">
              <input
                className="cell-input num"
                inputMode="decimal"
                value={draft.pct}
                aria-invalid={errors.pct !== undefined}
                onChange={(e) => setDraft({ ...draft, pct: e.target.value })}
              />
              <span className="muted">%</span>
            </span>
            {fieldError('pct')}
          </label>
        )}
        {p.method === 4 && (
          <label className="stacked">
            {t('fa.prof.unitsBasis')}
            <input
              className="cell-input"
              value={p.unitsBasis ?? ''}
              maxLength={50}
              aria-invalid={errors.units !== undefined}
              onChange={(e) => set({ unitsBasis: e.target.value })}
            />
            {fieldError('units')}
          </label>
        )}
        <label className="stacked">
          {t('fa.prof.start')}
          <select
            className="cell-input"
            value={p.startConvention}
            aria-invalid={errors.start !== undefined}
            onChange={(e) => set({ startConvention: Number(e.target.value) })}
          >
            {[1, 2, 3].map((v) => (
              <option key={v} value={v}>
                {t(`fa.start.${v}` as TextKey)}
              </option>
            ))}
          </select>
          {fieldError('start')}
        </label>
        <label className="stacked">
          {t('fa.prof.stop')}
          <select className="cell-input" value={p.stopConvention} onChange={(e) => set({ stopConvention: Number(e.target.value) })}>
            {[1, 2].map((v) => (
              <option key={v} value={v}>
                {t(`fa.stop.${v}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('fa.prof.rounding')}
          <select className="cell-input" value={p.roundingMode} onChange={(e) => set({ roundingMode: Number(e.target.value) })}>
            {[1, 2].map((v) => (
              <option key={v} value={v}>
                {t(`fa.rounding.${v}` as TextKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="stacked">
          {t('fa.prof.defaultLife')}
          <input
            className="cell-input num"
            inputMode="numeric"
            value={draft.life}
            aria-invalid={errors.life !== undefined}
            onChange={(e) => setDraft({ ...draft, life: e.target.value })}
          />
          {fieldError('life')}
        </label>
        <div className="stacked">
          <span>{t('fa.prof.books')}</span>
          {BOOKS.map(([bit, label]) => (
            <label key={bit} className="check inline">
              <input
                type="checkbox"
                checked={(p.allowedBooks & bit) !== 0}
                onChange={(e) => set({ allowedBooks: e.target.checked ? p.allowedBooks | bit : p.allowedBooks & ~bit })}
              />
              {t(label)}
            </label>
          ))}
          {fieldError('books')}
        </div>
        <label className="check inline">
          <input type="checkbox" checked={p.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
          {t('common.active')}
        </label>
      </fieldset>
      <ErrorBanner message={error} />
      {!readOnly && (
        <div className="actions">
          <button type="button" className="btn" disabled={!dirty || saving} onClick={() => setDraft(draftOf(initial))}>
            {t('common.cancel')}
          </button>
          <button type="button" className="btn primary" disabled={!dirty || saving || invalid} onClick={() => void save()}>
            {t('common.save')}
          </button>
        </div>
      )}
      {initial.id != null && initial.method !== 4 && initial.method !== 5 && <Preview profile={initial} />}
    </>
  );
}

/** Previzualizarea pe exemplul din M1 3.6 (stivuitorul de 98.400 lei pe 8 ani), modificabila; calculul e pe server. */
function Preview({ profile }: { readonly profile: DepreciationProfile }) {
  const [value, setValue] = useState('98.400,00');
  const [months, setMonths] = useState(String(profile.defaultLifeMonths ?? 96));
  const lifeMonths = /^\d{1,4}$/.test(months) ? Number(months) : 0;
  const preview = useDepreciationPreview(profile.id ?? undefined, value, lifeMonths);
  const plan = preview.data;
  const switchYear = plan?.switchMonth == null ? undefined : plan.months.find((m) => m.monthNo === plan.switchMonth)?.operatingYear;

  return (
    <section aria-label={t('fa.prof.preview')}>
      <h3 className="sec-h">{t('fa.prof.preview')}</h3>
      <div className="toolbar wrap">
        <label className="stacked">
          {t('fa.prof.previewValue')}
          <input className="cell-input num" inputMode="decimal" value={value} onChange={(e) => setValue(e.target.value)} />
        </label>
        <label className="stacked">
          {t('fa.prof.previewMonths')}
          <input className="cell-input num" inputMode="numeric" value={months} onChange={(e) => setMonths(e.target.value)} />
        </label>
      </div>
      {isRefusal(preview.error) && (
        <p className="field-error" role="alert">
          {problemMessage(preview.error)}
        </p>
      )}
      {plan !== undefined && (
        <>
          <table className="simple" aria-busy={preview.isFetching}>
            <thead>
              <tr>
                <th scope="col">{t('fa.prof.year')}</th>
                <th scope="col" className="num">
                  {t('fa.prof.yearAmount')}
                </th>
              </tr>
            </thead>
            <tbody>
              {plan.yearTotals.map((amount, i) => (
                <tr key={i} className={switchYear === i + 1 ? 'highlight' : undefined}>
                  <td>
                    {t('fa.prof.yearN', { n: i + 1 })}
                    {switchYear === i + 1 && <span className="pill">{t('fa.prof.switchHere')}</span>}
                  </td>
                  <td className="num">{money(amount)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {plan.switchMonth != null && <p className="muted small">{t('fa.prof.switchMonth', { n: plan.switchMonth })}</p>}
        </>
      )}
    </section>
  );
}
