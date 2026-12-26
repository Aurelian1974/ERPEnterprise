import { useMemo, useState, type ReactNode } from 'react';
import { DateInput } from '../components/DateInput';
import { useDraftGuard } from '../components/useDraftGuard';
import { formatAmount } from '../finance/cashApi';
import { todayIso } from '../format/date';
import { t, type TextKey } from '../i18n';
import {
  useAssetGroups,
  useClassifications,
  useDepreciationProfiles,
  useFixedAssetNomenclatures,
  type AssetGroupListItem,
  type ClassificationNode,
  type DepreciationProfile,
  type NomenclatureItem,
} from './fixedAssetsApi';
import { useDocumentLookups, type DocumentLookups } from './documentsApi';

// Partile comune ale ecranelor de documente M2 (pasul M2.7b): campurile unei fise (denumire, grupa, clasa, loc, responsabil, centru de cost, serie, an,
// garantie, observatii), panoul de stornare cu motiv si nomenclatoarele.

export interface DocumentOptions {
  readonly lookups: DocumentLookups;
  readonly groups: readonly AssetGroupListItem[];
  readonly classifications: readonly ClassificationNode[];
  /** Profilurile de amortizare si nomenclatoarele modulului (motivele duratei), pentru regimurile liniilor (M2.7d). */
  readonly profiles: readonly DepreciationProfile[];
  readonly reasons: readonly NomenclatureItem[];
}

/** Nomenclatoarele unui ecran de document; undefined pana se incarca toate. */
export function useDocumentOptions(): { data: DocumentOptions | undefined; isError: boolean; refetch: () => void } {
  const lookups = useDocumentLookups();
  const groups = useAssetGroups();
  const classifications = useClassifications();
  const profiles = useDepreciationProfiles();
  const nomenclatures = useFixedAssetNomenclatures();
  const data = useMemo(
    () =>
      lookups.data === undefined ||
      groups.data === undefined ||
      classifications.data === undefined ||
      profiles.data === undefined ||
      nomenclatures.data === undefined
        ? undefined
        : { lookups: lookups.data, groups: groups.data, classifications: classifications.data, profiles: profiles.data, reasons: nomenclatures.data.items },
    [lookups.data, groups.data, classifications.data, profiles.data, nomenclatures.data],
  );
  return {
    data,
    isError: lookups.isError || groups.isError || classifications.isError || profiles.isError || nomenclatures.isError,
    refetch: () => {
      void lookups.refetch();
      void groups.refetch();
      void classifications.refetch();
      void profiles.refetch();
      void nomenclatures.refetch();
    },
  };
}

/** Campurile descriptive si de loc ale unei fise, ca text pana la trimitere. */
export interface AssetLineDraft {
  readonly name: string;
  readonly assetGroupId: number | null;
  readonly classificationCode: string;
  readonly locationId: number | null;
  readonly responsibleEmployeeId: number | null;
  readonly costCenterId: number | null;
  /** Gestiunea de mijloace fixe (nomenclatorul CUSTODY, M4.1c), copiata pe locul fisei la validare. */
  readonly custodyId: number | null;
  readonly serialNumber: string;
  readonly manufactureYear: string;
  readonly warrantyUntil: string;
  readonly notes: string;
}

export const emptyLine = (assetGroupId: number | null = null): AssetLineDraft => ({
  name: '',
  assetGroupId,
  classificationCode: '',
  locationId: null,
  responsibleEmployeeId: null,
  costCenterId: null,
  custodyId: null,
  serialNumber: '',
  manufactureYear: '',
  warrantyUntil: '',
  notes: '',
});

interface LineSource {
  readonly name: string;
  readonly assetGroupId: number;
  readonly classificationCode?: string | null;
  readonly locationId?: number | null;
  readonly responsibleEmployeeId?: number | null;
  readonly costCenterId?: number | null;
  readonly custodyId?: number | null;
  readonly serialNumber?: string | null;
  readonly manufactureYear?: number | null;
  readonly warrantyUntil?: string | null;
  readonly notes?: string | null;
}

export const lineDraftOf = (l: LineSource): AssetLineDraft => ({
  name: l.name,
  assetGroupId: l.assetGroupId,
  classificationCode: l.classificationCode ?? '',
  locationId: l.locationId ?? null,
  responsibleEmployeeId: l.responsibleEmployeeId ?? null,
  costCenterId: l.costCenterId ?? null,
  custodyId: l.custodyId ?? null,
  serialNumber: l.serialNumber ?? '',
  manufactureYear: l.manufactureYear == null ? '' : String(l.manufactureYear),
  warrantyUntil: l.warrantyUntil ?? '',
  notes: l.notes ?? '',
});

const blank = (text: string) => (text.trim() === '' ? null : text.trim());

/** Campurile liniei pentru server; clasa dupa cod (necunoscuta = null, serverul propune clasa grupei). */
export function lineFields(draft: AssetLineDraft, classifications: readonly ClassificationNode[]) {
  const code = draft.classificationCode.trim();
  return {
    name: draft.name.trim(),
    assetGroupId: draft.assetGroupId ?? 0,
    classificationId: code === '' ? null : (classifications.find((c) => c.code === code)?.id ?? null),
    locationId: draft.locationId,
    responsibleEmployeeId: draft.responsibleEmployeeId,
    costCenterId: draft.costCenterId,
    custodyId: draft.custodyId,
    serialNumber: blank(draft.serialNumber),
    manufactureYear: blank(draft.manufactureYear) === null ? null : Number(draft.manufactureYear.trim()),
    warrantyUntil: blank(draft.warrantyUntil),
    notes: blank(draft.notes),
  };
}

export type LineErrorKey = 'fa.doc.nameRequired' | 'fa.doc.groupRequired' | 'fa.doc.classUnknown' | 'fa.asset.yearInvalid';

/** Erorile de forma ale liniei (regulile cu date raman pe server). */
export function lineErrors(draft: AssetLineDraft, classifications: readonly ClassificationNode[]): Partial<Record<keyof AssetLineDraft, LineErrorKey>> {
  const errors: Partial<Record<keyof AssetLineDraft, LineErrorKey>> = {};
  if (draft.name.trim() === '') {
    errors.name = 'fa.doc.nameRequired';
  }
  if (draft.assetGroupId === null) {
    errors.assetGroupId = 'fa.doc.groupRequired';
  }
  const code = draft.classificationCode.trim();
  if (code !== '' && !classifications.some((c) => c.code === code && c.isSelectable)) {
    errors.classificationCode = 'fa.doc.classUnknown';
  }
  const year = draft.manufactureYear.trim();
  if (year !== '' && (!/^\d{4}$/.test(year) || Number(year) < 1900 || Number(year) > 2100)) {
    errors.manufactureYear = 'fa.asset.yearInvalid';
  }
  return errors;
}

const idOf = (value: string) => (value === '' ? null : Number(value));

/** Campurile unei fise in formular; `extra` adauga campurile documentului (valoarea, bucatile, partea). */
export function AssetLineFields({
  draft,
  options,
  onChange,
  disabled,
  idPrefix,
  groupNatures,
  extra,
}: {
  readonly draft: AssetLineDraft;
  readonly options: DocumentOptions;
  readonly onChange: (draft: AssetLineDraft) => void;
  readonly disabled: boolean;
  readonly idPrefix: string;
  /** Naturile de grupa permise; lipsind, cele ale fiselor (1 corporale, 2 necorporale, 3 terenuri). */
  readonly groupNatures?: readonly number[];
  readonly extra?: ReactNode;
}) {
  const errors = lineErrors(draft, options.classifications);
  const set = (patch: Partial<AssetLineDraft>) => onChange({ ...draft, ...patch });
  const groups = options.groups.filter((g) => (g.isActive || g.id === draft.assetGroupId) && (groupNatures ?? [1, 2, 3]).includes(g.nature));
  const costCenters = options.lookups.dimensions.filter((d) => d.dimensionType === 'COST_CENTER');
  const custodies = options.reasons.filter((r) => r.kind === 'CUSTODY' && (r.isActive || r.id === draft.custodyId));
  const error = (key: keyof AssetLineDraft) =>
    errors[key] !== undefined && (
      <span className="field-error" role="alert">
        {t(errors[key])}
      </span>
    );
  return (
    <div className="cols3">
      <label className="stacked">
        {t('fa.asset.name')}
        <input
          className="cell-input"
          value={draft.name}
          maxLength={200}
          disabled={disabled}
          aria-invalid={errors.name !== undefined}
          onChange={(e) => set({ name: e.target.value })}
        />
        {error('name')}
      </label>
      <label className="stacked">
        {t('fa.doc.group')}
        <select
          className="cell-input"
          value={draft.assetGroupId ?? ''}
          disabled={disabled}
          aria-invalid={errors.assetGroupId !== undefined}
          onChange={(e) => set({ assetGroupId: idOf(e.target.value) })}
        >
          <option value="">{t('common.select')}</option>
          {groups.map((g) => (
            <option key={g.id} value={g.id}>{`${g.code} · ${g.name}`}</option>
          ))}
        </select>
        {error('assetGroupId')}
      </label>
      <label className="stacked">
        {t('fa.doc.classification')}
        <input
          className="cell-input mono"
          list={`${idPrefix}-classes`}
          value={draft.classificationCode}
          disabled={disabled}
          placeholder={t('fa.doc.classFromGroup')}
          aria-invalid={errors.classificationCode !== undefined}
          onChange={(e) => set({ classificationCode: e.target.value })}
        />
        <datalist id={`${idPrefix}-classes`}>
          {options.classifications
            .filter((c) => c.isSelectable && c.validTo == null)
            .map((c) => (
              <option key={c.id} value={c.code}>
                {c.name}
              </option>
            ))}
        </datalist>
        {error('classificationCode')}
      </label>
      {extra}
      <label className="stacked">
        {t('fa.asset.location')}
        <select className="cell-input" value={draft.locationId ?? ''} disabled={disabled} onChange={(e) => set({ locationId: idOf(e.target.value) })}>
          <option value="">—</option>
          {options.lookups.locations.map((l) => (
            <option key={l.id} value={l.id}>{`${l.code} · ${l.name}`}</option>
          ))}
        </select>
      </label>
      <label className="stacked">
        {t('fa.asset.responsible')}
        <select
          className="cell-input"
          value={draft.responsibleEmployeeId ?? ''}
          disabled={disabled}
          onChange={(e) => set({ responsibleEmployeeId: idOf(e.target.value) })}
        >
          <option value="">—</option>
          {options.lookups.employees.map((e) => (
            <option key={e.id} value={e.id}>{`${e.name} (${e.employeeNo})`}</option>
          ))}
        </select>
      </label>
      <label className="stacked">
        {t('fa.asset.costCenter')}
        <select className="cell-input" value={draft.costCenterId ?? ''} disabled={disabled} onChange={(e) => set({ costCenterId: idOf(e.target.value) })}>
          <option value="">—</option>
          {costCenters.map((d) => (
            <option key={d.id} value={d.id}>{`${d.code} · ${d.name}`}</option>
          ))}
        </select>
      </label>
      {custodies.length > 0 && (
        <label className="stacked">
          {t('fa.bmf.custody')}
          <select className="cell-input" value={draft.custodyId ?? ''} disabled={disabled} onChange={(e) => set({ custodyId: idOf(e.target.value) })}>
            <option value="">—</option>
            {custodies.map((c) => (
              <option key={c.id} value={c.id ?? ''}>{`${c.code} · ${c.name}`}</option>
            ))}
          </select>
        </label>
      )}
      <label className="stacked">
        {t('fa.asset.serial')}
        <input className="cell-input" value={draft.serialNumber} maxLength={100} disabled={disabled} onChange={(e) => set({ serialNumber: e.target.value })} />
      </label>
      <label className="stacked">
        {t('fa.asset.year')}
        <input
          className="cell-input"
          inputMode="numeric"
          value={draft.manufactureYear}
          maxLength={4}
          disabled={disabled}
          aria-invalid={errors.manufactureYear !== undefined}
          onChange={(e) => set({ manufactureYear: e.target.value })}
        />
        {error('manufactureYear')}
      </label>
      <label className="stacked">
        {t('fa.asset.warranty')}
        <DateInput value={draft.warrantyUntil} disabled={disabled} onChange={(value) => set({ warrantyUntil: value })} aria-label={t('fa.asset.warranty')} />
      </label>
    </div>
  );
}

/** Stornarea cu motiv si data (lipsind, data documentului), cu confirmare in pagina. */
export function ReversePanel({
  busy,
  onReverse,
  label = 'fa.doc.reverse',
}: {
  readonly busy: boolean;
  readonly onReverse: (reason: string, date: string | null) => void;
  readonly label?: TextKey;
}) {
  const [open, setOpen] = useState(false);
  return open ? (
    <ReverseForm busy={busy} label={label} onReverse={onReverse} onClose={() => setOpen(false)} />
  ) : (
    <button type="button" className="btn ghost" onClick={() => setOpen(true)}>
      {t(label)}
    </button>
  );
}

function ReverseForm({
  busy,
  label,
  onReverse,
  onClose,
}: {
  readonly busy: boolean;
  readonly label: TextKey;
  readonly onReverse: (reason: string, date: string | null) => void;
  readonly onClose: () => void;
}) {
  const [reason, setReason] = useState('');
  const [date, setDate] = useState(todayIso());
  // Raza `page`: stornarea insasi intreaba de modificarile fisei, nu de motivul pe care il trimite.
  useDraftGuard([reason, date], 'page');
  return (
    <fieldset>
      <legend>{t(label)}</legend>
      <div className="cols3">
        <label className="stacked">
          {t('fa.doc.reason')}
          <input className="cell-input" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
        </label>
        <label className="stacked">
          {t('fa.doc.reversalDate')}
          <DateInput value={date} onChange={setDate} aria-label={t('fa.doc.reversalDate')} />
        </label>
      </div>
      <div className="actions">
        <button type="button" className="btn ghost" onClick={onClose}>
          {t('common.cancel')}
        </button>
        <button
          type="button"
          className="btn danger"
          disabled={busy || reason.trim() === ''}
          onClick={() => onReverse(reason.trim(), date === '' ? null : date)}
        >
          {t(label)}
        </button>
      </div>
    </fieldset>
  );
}

/** Suma calculata de server, afisata in format romanesc. */
const amount = new Intl.NumberFormat('ro-RO', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
/** Suma afisata: textul de pe server (plan 5.1, E19) fara calcule cu number; numarul ramane pana la trecerea tuturor DTO-urilor. */
export const money = (value: string | number | null | undefined) =>
  value == null ? '—' : typeof value === 'string' ? formatAmount(value) : amount.format(value);
