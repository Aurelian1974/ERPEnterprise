import type { components } from '../api/schema';
import { requestNumber, requestNumberOrNull } from '../format/money';
import { t, type TextKey } from '../i18n';
import type { DepreciationProfile, NomenclatureItem } from './fixedAssetsApi';

// Regimurile unei linii de intrare (pasul M2.7d): profilul, durata si motivul duratei in afara intervalului clasei, editate pe ciorna. Regulile cu date
// (profilul permis de grupa, intervalul clasei, dreptul de durata in afara intervalului) raman pe server.

type BookInput = components['schemas']['AssetIntakeBookInput'];
type BookSource = components['schemas']['AssetIntakeBookDto'];

/** Un regim in formular: durata ca text pana la trimitere; restul valorilor (amortizarea anterioara, valoarea reziduala) se pastreaza. */
export interface BookDraft {
  readonly bookCode: string;
  readonly profileId: number;
  readonly life: string;
  readonly reasonId: number | null;
  readonly base: BookInput;
}

/** Regimurile salvate ale liniei, ca formular. */
export const bookDraftsOf = (books: readonly BookSource[]): BookDraft[] =>
  books.map((b) => ({
    bookCode: b.bookCode,
    profileId: b.depreciationProfileId,
    life: String(b.usefulLifeMonths),
    reasonId: b.lifeReasonId ?? null,
    base: {
      bookCode: b.bookCode,
      depreciationProfileId: b.depreciationProfileId,
      usefulLifeMonths: b.usefulLifeMonths,
      lifeReasonId: b.lifeReasonId ?? null,
      priorDepreciationMonths: b.priorDepreciationMonths,
      priorAccumulatedDepreciation: requestNumber(b.priorAccumulatedDepreciation),
      salvageValue: requestNumber(b.salvageValue),
      unitsTotal: requestNumberOrNull(b.unitsTotal),
    },
  }));

/** Regimurile pentru server, cu profilul, durata si motivul din formular. */
export const bookInputs = (drafts: readonly BookDraft[]): BookInput[] =>
  drafts.map((d) => ({
    ...d.base,
    depreciationProfileId: d.profileId,
    usefulLifeMonths: Number(d.life.trim()),
    lifeReasonId: d.reasonId,
  }));

/** Erorile de forma ale regimurilor, pe codul regimului. */
export function bookErrors(drafts: readonly BookDraft[]): Partial<Record<string, TextKey>> {
  const errors: Partial<Record<string, TextKey>> = {};
  for (const d of drafts) {
    const life = d.life.trim();
    if (!/^\d+$/.test(life) || Number(life) < 1 || Number(life) > 1200) {
      errors[d.bookCode] = 'fa.intake.lifeInvalid';
    }
  }
  return errors;
}

/** Masca regimului in AllowedBooks al profilului: 1 contabil, 2 fiscal, 4 IFRS. */
export const bookMask = (bookCode: string) => (bookCode === 'BOOK' ? 1 : bookCode === 'TAX' ? 2 : 4);

/** Profilurile de ales pe un regim: active si permise pe regim, plus cel curent. */
export const profilesFor = (bookCode: string, profiles: readonly DepreciationProfile[], current: number) =>
  profiles.filter((p) => p.id != null && ((p.isActive && (p.allowedBooks & bookMask(bookCode)) !== 0) || p.id === current));

/** Motivele de durata in afara intervalului clasei (motivele de tipul 5), active, plus cel curent. */
export const lifeReasonsOf = (items: readonly NomenclatureItem[], current: number | null = null) =>
  items.filter((i) => i.kind === 'REASON' && i.reasonKind === 5 && i.id != null && (i.isActive || i.id === current));

/** Tabelul regimurilor unei linii. */
export function BooksEditor({
  drafts,
  profiles,
  reasons,
  disabled,
  onChange,
  label,
}: {
  readonly drafts: readonly BookDraft[];
  readonly profiles: readonly DepreciationProfile[];
  readonly reasons: readonly NomenclatureItem[];
  readonly disabled: boolean;
  readonly onChange: (drafts: BookDraft[]) => void;
  readonly label: string;
}) {
  const errors = bookErrors(drafts);
  const set = (index: number, patch: Partial<BookDraft>) => onChange(drafts.map((d, i) => (i === index ? { ...d, ...patch } : d)));
  return (
    <table className="simple" aria-label={label}>
      <thead>
        <tr>
          <th scope="col">{t('fa.asset.book')}</th>
          <th scope="col">{t('fa.asset.profile')}</th>
          <th scope="col">{t('fa.asset.life')}</th>
          <th scope="col">{t('fa.intake.lifeReason')}</th>
        </tr>
      </thead>
      <tbody>
        {drafts.map((d, i) => {
          const error = errors[d.bookCode];
          return (
            <tr key={d.bookCode}>
              <td className="mono">{d.bookCode}</td>
              <td>
                <select
                  className="cell-input"
                  value={d.profileId}
                  disabled={disabled}
                  aria-label={`${t('fa.asset.profile')} ${d.bookCode}`}
                  onChange={(e) => set(i, { profileId: Number(e.target.value) })}
                >
                  {profilesFor(d.bookCode, profiles, d.profileId).map((p) => (
                    <option key={p.id} value={p.id ?? ''}>{`${p.code} · ${p.name}`}</option>
                  ))}
                </select>
              </td>
              <td>
                <input
                  className="cell-input num"
                  inputMode="numeric"
                  value={d.life}
                  disabled={disabled}
                  aria-invalid={error !== undefined}
                  aria-label={`${t('fa.asset.life')} ${d.bookCode}`}
                  onChange={(e) => set(i, { life: e.target.value })}
                />
                {error !== undefined && (
                  <span className="field-error" role="alert">
                    {t(error)}
                  </span>
                )}
              </td>
              <td>
                <select
                  className="cell-input"
                  value={d.reasonId ?? ''}
                  disabled={disabled}
                  aria-label={`${t('fa.intake.lifeReason')} ${d.bookCode}`}
                  onChange={(e) => set(i, { reasonId: e.target.value === '' ? null : Number(e.target.value) })}
                >
                  <option value="">—</option>
                  {lifeReasonsOf(reasons, d.reasonId).map((r) => (
                    <option key={r.id} value={r.id ?? ''}>{`${r.code} · ${r.name}`}</option>
                  ))}
                </select>
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
