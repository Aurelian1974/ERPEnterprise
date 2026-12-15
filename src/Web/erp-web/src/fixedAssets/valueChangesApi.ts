import { decimalOrNull } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { fileToBase64, saveBlob } from '../api/download';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { parseAmount } from './fixedAssetsApi';

// Mijloace fixe › modificarile de valoare (02.15 M4 3.2; macheta m4-02; pasul M4.2): modernizarea din factura sau manuala, ca valoare adaugata sau componenta noua.

type S = components['schemas'];
export type ValueChangeListItem = S['AssetValueChangeListItemDto'];
export type ValueChange = S['AssetValueChangeDto'];
export type ValueChangeLine = S['AssetValueChangeLineDto'];
export type ValueChangeBook = S['AssetValueChangeBookDto'];
export type PendingIntake = S['PendingAssetIntakeDto'];
export type ValueChangeAttachment = S['ValueChangeAttachmentDto'];

export const VALUE_CHANGE_DOCUMENT_TYPE = 'FixedAssets.AssetValueChange';
export const IMPROVEMENT_FROM_INVOICE = 'ValueChange.ImprovementFromInvoice';
/** Comportamentele disponibile acum (M4.2); celelalte feluri vin cu pasii M4.3-M4.6. */
export const AVAILABLE_BEHAVIORS: readonly string[] = [IMPROVEMENT_FROM_INVOICE, 'ValueChange.Improvement'];

export interface ValueChangeLineDraft {
  readonly assetId: number;
  readonly inventoryNumber: string;
  readonly name: string;
  /** Valoarea manuala; pe factura o da linia facturii. */
  readonly amount: string;
  readonly remainingLife: string;
  readonly asComponent: boolean;
  readonly componentName: string;
  readonly invoiceId: number | null;
  readonly invoiceLineId: number | null;
  readonly source: string;
}

export interface ValueChangeDraft {
  readonly transactionTypeId: number | null;
  readonly date: string;
  /** Luna de efect (aaaa-ll-01); goala = luna urmatoare datei. */
  readonly effectiveMonth: string;
  readonly reasonId: number | null;
  readonly constructionId: number | null;
  readonly notes: string;
  readonly lines: readonly ValueChangeLineDraft[];
}

export type ValueChangeErrorKey =
  'fa.mvm.transactionRequired' | 'fa.mvm.dateRequired' | 'fa.mvm.linesRequired' | 'fa.mvm.amountInvalid' | 'fa.mvm.lifeInvalid' | 'fa.mvm.sourceRequired';

const lifeOk = (text: string) => text.trim() === '' || (/^\d+$/.test(text.trim()) && Number(text) >= 1 && Number(text) <= 1200);

/** Erorile de forma; starea fisei, componenta pe grupa si durata pe bunul amortizat complet le verifica serverul. */
export function valueChangeErrors(draft: ValueChangeDraft, fromInvoice: boolean): ValueChangeErrorKey[] {
  const errors: ValueChangeErrorKey[] = [];
  if (draft.transactionTypeId === null) {
    errors.push('fa.mvm.transactionRequired');
  }
  if (draft.date === '') {
    errors.push('fa.mvm.dateRequired');
  }
  if (draft.lines.length === 0) {
    errors.push('fa.mvm.linesRequired');
  }
  if (fromInvoice && draft.lines.some((l) => l.invoiceLineId === null)) {
    errors.push('fa.mvm.sourceRequired');
  }
  if (!fromInvoice && draft.lines.some((l) => (parseAmount(l.amount) ?? 0) <= 0)) {
    errors.push('fa.mvm.amountInvalid');
  }
  if (draft.lines.some((l) => !lifeOk(l.remainingLife))) {
    errors.push('fa.mvm.lifeInvalid');
  }
  return errors;
}

/** Luna urmatoare datei documentului (implicitul serverului), aaaa-ll-01. */
export function nextMonth(date: string): string {
  const [y, m] = date.split('-').map(Number);
  if (y === undefined || m === undefined || Number.isNaN(y) || Number.isNaN(m)) {
    return '';
  }
  return m === 12 ? `${y + 1}-01-01` : `${y}-${String(m + 1).padStart(2, '0')}-01`;
}

/** Liniile facturilor cu imobilizari ramase de preluat (felul 1, mijloc fix), pentru modernizarea din factura. */
export const improvementSources = (pending: readonly PendingIntake[]) => pending.filter((p) => p.kind === 1);

export const valueChangeKeys = {
  all: ['fixed-assets', 'value-changes'] as const,
  list: (status: number | undefined) => ['fixed-assets', 'value-changes', 'list', status ?? 0] as const,
  detail: (id: number) => ['fixed-assets', 'value-changes', 'detail', id] as const,
  attachments: (id: number) => ['fixed-assets', 'value-changes', 'attachments', id] as const,
};

/** Lista documentelor unui fel (IMPROVEMENT pe ecranul Modernizari, IMPAIRMENT si IMPAIRMENT_REVERSAL pe Deprecieri). */
export function useValueChanges(status: number | undefined, changeKind?: string) {
  return useQuery({
    queryKey: [...valueChangeKeys.list(status), changeKind ?? ''] as const,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/value-changes', {
          params: { query: { ...(status === undefined ? {} : { status }), ...(changeKind === undefined ? {} : { changeKind }) } },
          signal,
        }),
      ),
  });
}

export function useValueChange(id: number | undefined) {
  return useQuery({
    queryKey: valueChangeKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/value-changes/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

const text = (value: string) => (value.trim() === '' ? null : value.trim());

export const lineBody = (l: ValueChangeLineDraft, fromInvoice: boolean) => ({
  assetId: l.assetId,
  amount: fromInvoice ? null : decimalOrNull(parseAmount(l.amount)),
  remainingLifeMonths: l.remainingLife.trim() === '' ? null : Number(l.remainingLife),
  asComponent: l.asComponent,
  componentName: l.asComponent ? text(l.componentName) : null,
  invoiceId: fromInvoice ? l.invoiceId : null,
  invoiceLineId: fromInvoice ? l.invoiceLineId : null,
});

const header = (draft: ValueChangeDraft) => ({
  documentDate: draft.date,
  effectiveMonth: draft.effectiveMonth === '' ? null : draft.effectiveMonth,
  reasonId: draft.reasonId,
  constructionId: draft.constructionId,
  notes: text(draft.notes),
});

export const valueChangeApi = {
  create: async (draft: ValueChangeDraft, fromInvoice: boolean) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes', {
        body: { transactionTypeId: draft.transactionTypeId ?? 0, ...header(draft), lines: draft.lines.map((l) => lineBody(l, fromInvoice)) },
      }),
    ),
  save: async (id: number, draft: ValueChangeDraft, fromInvoice: boolean, rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/value-changes/{id}', {
        params: { path: { id } },
        body: { id, ...header(draft), lines: draft.lines.map((l) => lineBody(l, fromInvoice)), rowVersion },
      }),
    ),
  validate: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes/{id}/validate', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  reverse: async (id: number, rowVersion: string, reason: string, reversalDate: string | null) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes/{id}/reverse', {
        params: { path: { id } },
        body: { id, reason, reversalDate, rowVersion },
      }),
    ),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
};

// ---------- Deprecierea si reluarea ei (02.15 M4 3.2, 4.3; macheta m4-03; pasul M4.3) ----------

export const IMPAIRMENT = 'IMPAIRMENT';
export const IMPAIRMENT_REVERSAL = 'IMPAIRMENT_REVERSAL';
export const IMPAIRMENT_BEHAVIOR = 'ValueChange.Impairment';
export const IMPAIRMENT_REVERSAL_BEHAVIOR = 'ValueChange.ImpairmentReversal';

/** O linie a deprecierii: valoarea recuperabila din raport sau suma introdusa direct (una dintre ele); suma finala o calculeaza serverul la validare. */
export interface ImpairmentLineDraft {
  readonly assetId: number;
  readonly inventoryNumber: string;
  readonly name: string;
  readonly recoverable: string;
  readonly amount: string;
}

export type ImpairmentErrorKey = 'fa.mvm.dateRequired' | 'fa.mvm.linesRequired' | 'fa.dep.valueRequired';

export function impairmentErrors(date: string, lines: readonly ImpairmentLineDraft[]): ImpairmentErrorKey[] {
  const errors: ImpairmentErrorKey[] = [];
  if (date === '') {
    errors.push('fa.mvm.dateRequired');
  }
  if (lines.length === 0) {
    errors.push('fa.mvm.linesRequired');
  }
  const valid = (l: ImpairmentLineDraft) => {
    const recoverable = parseAmount(l.recoverable);
    const amount = parseAmount(l.amount);
    return (
      (l.recoverable.trim() === '') !== (l.amount.trim() === '') &&
      (l.recoverable.trim() === '' || (recoverable !== undefined && recoverable >= 0)) &&
      (l.amount.trim() === '' || (amount !== undefined && amount > 0))
    );
  };
  if (lines.some((l) => !valid(l))) {
    errors.push('fa.dep.valueRequired');
  }
  return errors;
}

export const impairmentLineBody = (l: ImpairmentLineDraft) => ({
  assetId: l.assetId,
  amount: l.amount.trim() === '' ? null : decimalOrNull(parseAmount(l.amount)),
  recoverableValue: l.recoverable.trim() === '' ? null : decimalOrNull(parseAmount(l.recoverable)),
  asComponent: false,
});

export interface ImpairmentHeader {
  readonly transactionTypeId: number;
  readonly date: string;
  readonly effectiveMonth: string;
  readonly reasonId: number | null;
  readonly notes: string;
}

const impairmentHeader = (h: ImpairmentHeader) => ({
  documentDate: h.date,
  effectiveMonth: h.effectiveMonth === '' ? null : h.effectiveMonth,
  reasonId: h.reasonId,
  constructionId: null,
  notes: text(h.notes),
});

export const impairmentApi = {
  create: async (h: ImpairmentHeader, lines: readonly ImpairmentLineDraft[], impairmentId: number | null) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes', {
        body: { transactionTypeId: h.transactionTypeId, ...impairmentHeader(h), lines: lines.map(impairmentLineBody), impairmentId },
      }),
    ),
  save: async (id: number, h: ImpairmentHeader, lines: readonly ImpairmentLineDraft[], rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/value-changes/{id}', {
        params: { path: { id } },
        body: { id, ...impairmentHeader(h), lines: lines.map(impairmentLineBody), rowVersion },
      }),
    ),
};

export function useValueChangeAttachments(id: number) {
  return useQuery({
    queryKey: valueChangeKeys.attachments(id),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/value-changes/{id}/attachments', { params: { path: { id } }, signal })),
  });
}

export const attachmentApi = {
  attach: async (id: number, file: File) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes/{id}/attachments', {
        params: { path: { id } },
        body: { id, fileName: file.name, content: await fileToBase64(file) },
      }),
    ),
  download: async (id: number, attachment: ValueChangeAttachment) => {
    const blob = unwrap(
      await api.GET('/api/fixed-assets/value-changes/{id}/attachments/{attachmentId}', {
        params: { path: { id, attachmentId: attachment.id } },
        parseAs: 'blob',
      }),
    );
    saveBlob(blob, attachment.fileName);
  },
};

// ---------- Reevaluarea ocazionala (02.15 M4 3.2, 4.4; macheta m4-04; pasul M4.4) ----------

export const REVALUATION = 'REVALUATION';
export const REVALUATION_BEHAVIOR = 'ValueChange.Revaluation';
/** Procesul-verbal de reevaluare tipărit (plan 5.1, E12): ciorna are efectul calculat ca la validare. */
export const revaluationReportPath = (id: number) => `/api/fixed-assets/value-changes/${String(id)}/revaluation-report`;

/** O linie a reevaluarii: valoarea justa din raport (obligatorie) si, optional, durata ramasa noua; efectul il calculeaza serverul la validare. */
export interface RevaluationLineDraft {
  readonly assetId: number;
  readonly inventoryNumber: string;
  readonly name: string;
  readonly fairValue: string;
  readonly remainingLife: string;
  /** Costul de înlocuire brut din raport (răspunsul 6): la fișa cu valoarea netă zero dă brutul nou; gol = metoda netă. */
  readonly replacementCost?: string;
}

export type RevaluationErrorKey =
  'fa.mvm.dateRequired' | 'fa.mvm.linesRequired' | 'fa.rev.fairValueRequired' | 'fa.mvm.lifeInvalid' | 'fa.rev.replacementCostInvalid';

/** allowMissing: reevaluarea în masă (MVM-REVM) păstrează în ciornă fișele fără valoare justă (vin din import); validarea le cere. */
export function revaluationErrors(date: string, lines: readonly RevaluationLineDraft[], allowMissing = false): RevaluationErrorKey[] {
  const errors: RevaluationErrorKey[] = [];
  if (date === '') {
    errors.push('fa.mvm.dateRequired');
  }
  if (lines.length === 0) {
    errors.push('fa.mvm.linesRequired');
  }
  if (
    lines.some((l) => {
      if (allowMissing && l.fairValue.trim() === '') return false;
      const value = parseAmount(l.fairValue);
      return value === undefined || value < 0;
    })
  ) {
    errors.push('fa.rev.fairValueRequired');
  }
  if (lines.some((l) => !lifeOk(l.remainingLife))) {
    errors.push('fa.mvm.lifeInvalid');
  }
  if (
    lines.some((l) => {
      const text = (l.replacementCost ?? '').trim();
      if (text === '') return false;
      const cost = parseAmount(text);
      const fair = parseAmount(l.fairValue);
      return cost === undefined || cost <= 0 || (fair !== undefined && cost < fair);
    })
  ) {
    errors.push('fa.rev.replacementCostInvalid');
  }
  return errors;
}

export const revaluationLineBody = (l: RevaluationLineDraft) => ({
  assetId: l.assetId,
  recoverableValue: l.fairValue.trim() === '' ? null : decimalOrNull(parseAmount(l.fairValue)),
  remainingLifeMonths: l.remainingLife.trim() === '' ? null : Number(l.remainingLife),
  replacementCost: (l.replacementCost ?? '').trim() === '' ? null : decimalOrNull(parseAmount(l.replacementCost ?? '')),
  asComponent: false,
});

export const revaluationApi = {
  create: async (h: ImpairmentHeader, lines: readonly RevaluationLineDraft[]) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes', {
        body: { transactionTypeId: h.transactionTypeId, ...impairmentHeader(h), lines: lines.map(revaluationLineBody), impairmentId: null },
      }),
    ),
  save: async (id: number, h: ImpairmentHeader, lines: readonly RevaluationLineDraft[], rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/value-changes/{id}', {
        params: { path: { id } },
        body: { id, ...impairmentHeader(h), lines: lines.map(revaluationLineBody), rowVersion },
      }),
    ),
};

// ---------- Reevaluarea în masă (02.15 M4 3.2, 4.5; macheta m4-05; pasul M4.5) ----------

export const MASS_REVALUATION_BEHAVIOR = 'ValueChange.MassRevaluation';
export type RevaluationPreview = S['RevaluationPreviewDto'];

export interface MassRevaluationDraft {
  readonly transactionTypeId: number;
  readonly date: string;
  readonly effectiveMonth: string;
  readonly reasonId: number | null;
  readonly notes: string;
  readonly assetGroupId: number | null;
  readonly locationId: number | null;
  readonly custodyId: number | null;
  readonly classificationCode: string;
}

export const massRevaluationApi = {
  create: async (d: MassRevaluationDraft) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes/mass-revaluation', {
        body: {
          transactionTypeId: d.transactionTypeId,
          documentDate: d.date,
          effectiveMonth: d.effectiveMonth === '' ? null : d.effectiveMonth,
          reasonId: d.reasonId,
          notes: text(d.notes),
          assetGroupId: d.assetGroupId,
          locationId: d.locationId,
          custodyId: d.custodyId,
          classificationCode: text(d.classificationCode),
        },
      }),
    ),
  importReport: async (id: number, file: File, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes/{id}/revaluation-import', {
        params: { path: { id } },
        body: { id, fileName: file.name, content: await fileToBase64(file), rowVersion },
      }),
    ),
};

export function useRevaluationPreview(id: number, enabled: boolean) {
  return useQuery({
    queryKey: [...valueChangeKeys.detail(id), 'preview'] as const,
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/value-changes/{id}/revaluation-preview', { params: { path: { id } }, signal })),
  });
}

// ---------- Schimbarea estimărilor și reclasificarea (02.15 M4 3.2, 4.9; pasul M4.6) ----------

export const ESTIMATE = 'ESTIMATE';
export const RECLASS = 'RECLASS';
export const ESTIMATE_BEHAVIOR = 'ValueChange.UsefulLife';
export const RECLASS_BEHAVIOR = 'ValueChange.Reclassification';

/** O linie: la estimare regimul și estimările noi (cel puțin una), la reclasificare grupa și, opțional, clasa nouă. */
export interface EstimateLineDraft {
  readonly assetId: number;
  readonly inventoryNumber: string;
  readonly name: string;
  readonly bookCode: string;
  readonly remainingLife: string;
  readonly profileId: number | null;
  readonly salvage: string;
  /** Unitățile totale noi (metoda pe unități de producție; plan 5.1, E11); gol = neschimbate. */
  readonly units: string;
  readonly groupId: number | null;
  readonly classificationId: number | null;
  /** Cauza reclasificării: 1 reclasificare (durata rămâne), 2 corectarea încadrării (durata fiscală rămasă nouă, opțională). */
  readonly cause: number | null;
}

export const RECLASS_CAUSE_RECLASS = 1;
export const RECLASS_CAUSE_CORRECTION = 2;

export type EstimateErrorKey =
  | 'fa.mvm.dateRequired'
  | 'fa.mvm.linesRequired'
  | 'fa.mvm.lifeInvalid'
  | 'fa.est.changeRequired'
  | 'fa.est.salvageInvalid'
  | 'fa.est.groupRequired'
  | 'fa.est.causeRequired'
  | 'fa.est.unitsInvalid';

export function estimateErrors(kind: string, date: string, lines: readonly EstimateLineDraft[]): EstimateErrorKey[] {
  const errors: EstimateErrorKey[] = [];
  if (date === '') errors.push('fa.mvm.dateRequired');
  if (lines.length === 0) errors.push('fa.mvm.linesRequired');
  if (kind === RECLASS) {
    if (lines.some((l) => l.groupId === null)) errors.push('fa.est.groupRequired');
    if (lines.some((l) => l.cause === null)) errors.push('fa.est.causeRequired');
    if (lines.some((l) => l.cause === RECLASS_CAUSE_CORRECTION && l.remainingLife.trim() !== '' && !lifeOk(l.remainingLife))) errors.push('fa.mvm.lifeInvalid');
    return errors;
  }
  if (lines.some((l) => !lifeOk(l.remainingLife))) errors.push('fa.mvm.lifeInvalid');
  if (lines.some((l) => l.salvage.trim() !== '' && (parseAmount(l.salvage) ?? -1) < 0)) errors.push('fa.est.salvageInvalid');
  if (lines.some((l) => l.units.trim() !== '' && (parseAmount(l.units) ?? 0) <= 0)) errors.push('fa.est.unitsInvalid');
  if (lines.some((l) => l.remainingLife.trim() === '' && l.profileId === null && l.salvage.trim() === '' && l.units.trim() === ''))
    errors.push('fa.est.changeRequired');
  return errors;
}

export const estimateLineBody = (kind: string, l: EstimateLineDraft) =>
  kind === RECLASS
    ? {
        assetId: l.assetId,
        asComponent: false,
        newAssetGroupId: l.groupId,
        newClassificationId: l.classificationId,
        reclassCause: l.cause,
        remainingLifeMonths: l.cause === RECLASS_CAUSE_CORRECTION && l.remainingLife.trim() !== '' ? Number(l.remainingLife) : null,
      }
    : {
        assetId: l.assetId,
        asComponent: false,
        bookCode: l.bookCode,
        remainingLifeMonths: l.remainingLife.trim() === '' ? null : Number(l.remainingLife),
        newDepreciationProfileId: l.profileId,
        newSalvageValue: l.salvage.trim() === '' ? null : decimalOrNull(parseAmount(l.salvage)),
        newUnitsTotal: l.units.trim() === '' ? null : decimalOrNull(parseAmount(l.units)),
      };

export const estimateApi = {
  create: async (kind: string, h: ImpairmentHeader, lines: readonly EstimateLineDraft[]) =>
    unwrap(
      await api.POST('/api/fixed-assets/value-changes', {
        body: { transactionTypeId: h.transactionTypeId, ...impairmentHeader(h), lines: lines.map((l) => estimateLineBody(kind, l)), impairmentId: null },
      }),
    ),
  save: async (kind: string, id: number, h: ImpairmentHeader, lines: readonly EstimateLineDraft[], rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/value-changes/{id}', {
        params: { path: { id } },
        body: { id, ...impairmentHeader(h), lines: lines.map((l) => estimateLineBody(kind, l)), rowVersion },
      }),
    ),
};
