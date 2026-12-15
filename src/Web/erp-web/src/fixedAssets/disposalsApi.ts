import { decimalOf, decimalOrNull } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { parseAmount } from './fixedAssetsApi';

// Mijloace fixe › Ieșiri (02.15 M5; macheta m5-03; pașii M5.1, M5.2): casarea IMF-CAS cu comisia, aprobarea și materialele recuperate (intrarea NIR-REC în
// Stocuri la validare); celelalte ieșiri vin cu pașii lor.

type S = components['schemas'];
export type DisposalListItem = S['AssetDisposalListItemDto'];
export type Disposal = S['AssetDisposalDto'];
export type DisposalLine = S['AssetDisposalLineDto'];
export type DisposalBook = S['AssetDisposalBookDto'];
export type RecoveryVariant = S['RecoveryVariantDto'];
export type DisposalCharge = S['AssetDisposalChargeDto'];

export const DISPOSAL_DOCUMENT_TYPE = 'FixedAssets.AssetDisposal';
export const SCRAP_BEHAVIOR = 'Disposal.Scrap';
export const DISPOSAL_KINDS = ['SALE', 'SCRAP', 'SHORTAGE', 'DONATION', 'CONTRIBUTION', 'GROUP', 'TO_OB'] as const;

/** Ieșirile create din acest ecran, cu comportamentul tranzacției lor: casarea (M5.1), donația și aportul (M5.5), lipsa (M5.6), trecerea în OB (M6.4). */
export const MANUAL_KINDS = {
  SCRAP: 'Disposal.Scrap',
  DONATION: 'Disposal.Donation',
  CONTRIBUTION: 'Disposal.Contribution',
  SHORTAGE: 'Disposal.CountShortage',
  TO_OB: 'Disposal.ToInventoryObject',
} as const;
export type ManualKind = keyof typeof MANUAL_KINDS;
/** Ieșirile cu comisie care constată starea fiecărui bun (procesul-verbal 14-2-3/aA, M5.1). */
export const hasCondition = (kind: ManualKind): boolean => kind === 'SCRAP' || kind === 'TO_OB';
export const isManualKind = (kind: string): kind is ManualKind => Object.hasOwn(MANUAL_KINDS, kind);

/** Contul titlurilor primite la aport: 261, 262, 263, 265 sau un analitic al lor (ca regula serverului). */
export const investmentAccountValid = (code: string) => /^26[1235](\.[0-9A-Za-z.]+)?$/.test(code.trim());

export interface DisposalMemberDraft {
  readonly employeeId: number | null;
  readonly isChairman: boolean;
  readonly role: string;
}

/** Un material recuperat din ciornă: cantitatea și prețul ca text românesc; valoarea o calculează serverul la salvare. */
export interface RecoveryDraft {
  readonly itemVariantId: number;
  readonly label: string;
  readonly uomCode: string;
  readonly qty: string;
  readonly unitPrice: string;
}

/** Tratamentul lipsei: 1 imputată, 2 neimputabilă, 3 acoperită de asigurare (0 = neales). */
export const SHORTAGE_TREATMENTS = [1, 2, 3] as const;

/** Imputarea unei fișe lipsă: angajatul sau terțul, suma fără TVA (text românesc), scadența și actul de imputare. */
export interface ChargeDraft {
  readonly treatment: number;
  readonly employeeId: number | null;
  readonly partner: { readonly id: number; readonly name: string } | null;
  readonly amount: string;
  readonly dueDate: string;
  readonly decisionRef: string;
  /** Lipsa neimputabilă din calamitate sau forță majoră (răspunsul 7): valoarea fiscală rămasă e deductibilă. */
  readonly isCalamity: boolean;
}

export const emptyCharge: ChargeDraft = { treatment: 0, employeeId: null, partner: null, amount: '', dueDate: '', decisionRef: '', isCalamity: false };

/** O fișă din ciornă; valoarea de aport (numai la aport) ca text românesc; tratamentul lipsei (numai la lipsă). */
export interface DisposalAssetDraft {
  readonly id: number;
  readonly inventoryNumber: string;
  readonly name: string;
  readonly incomeAmount: string;
  readonly charge: ChargeDraft;
  /** Starea bunului constatată de comisie (casarea și trecerea în OB; tipărită în procesul-verbal). */
  readonly conditionNote?: string;
  /** Valoarea bunului din contractul de donație (numai la donație; informativă, contarea rămâne pe valoarea netă). */
  readonly contractValue?: string;
  /** Articolul obiect de inventar în care trece fișa (numai la trecerea în OB). */
  readonly inUseItem: { readonly id: number; readonly label: string } | null;
}

export interface DisposalDraft {
  readonly kind: ManualKind;
  readonly transactionTypeId: number | null;
  readonly date: string;
  readonly reasonId: number | null;
  readonly notes: string;
  readonly partner: { readonly id: number; readonly name: string } | null;
  readonly contractRef: string;
  readonly isSponsorship: boolean;
  readonly investmentAccountCode: string;
  /** Motivul trecerii în OB (răspunsul 2 al expertului contabil): 1 eroare curentă, 2 eroare din exerciții anterioare (1174), 3 nu mai e mijloc fix. */
  readonly toInUseCause: number | null;
  readonly assets: readonly DisposalAssetDraft[];
  readonly members: readonly DisposalMemberDraft[];
  readonly warehouseId: number | null;
  readonly recoveries: readonly RecoveryDraft[];
}

export type DisposalErrorKey =
  | 'fa.mvm.dateRequired'
  | 'fa.mvm.linesRequired'
  | 'fa.pif.memberRequired'
  | 'fa.pif.oneChairman'
  | 'fa.pif.duplicateMember'
  | 'fa.imf.recoveryWarehouseRequired'
  | 'fa.imf.recoveryQtyInvalid'
  | 'fa.imf.recoveryPriceInvalid'
  | 'fa.imf.partnerRequired'
  | 'fa.imf.contractRequired'
  | 'fa.imf.investmentAccountInvalid'
  | 'fa.imf.contributionValueInvalid'
  | 'fa.imf.treatmentRequired'
  | 'fa.imf.chargePersonRequired'
  | 'fa.imf.chargeAmountInvalid'
  | 'fa.imf.inUseItemRequired'
  | 'fa.imf.contractValueInvalid'
  | 'fa.imf.toInUseCauseRequired';

/**
 * Erorile de formă ale ciornei: data, fișele, comisia (membrii aleși, un singur președinte, fără repetări); la donație și aport partenerul și contractul,
 * la aport contul titlurilor și valoarea de aport a fiecărei fișe. Președintele și aprobarea casării se cer la validare.
 */
/** Materialele recuperate ale unei casări (mijloace fixe, M5.2; obiecte de inventar, M6.3): gestiunea NIR-REC și liniile. */
export interface RecoveryState {
  readonly warehouseId: number | null;
  readonly recoveries: readonly RecoveryDraft[];
}

export type RecoveryErrorKey = 'fa.imf.recoveryWarehouseRequired' | 'fa.imf.recoveryQtyInvalid' | 'fa.imf.recoveryPriceInvalid';

/** Gestiunea e obligatorie cu materiale; cantitatea pozitivă și prețul cel puțin zero (serverul rămâne autoritatea). */
export function recoveryErrors(state: RecoveryState): RecoveryErrorKey[] {
  const errors: RecoveryErrorKey[] = [];
  if (state.recoveries.length > 0 && state.warehouseId === null) errors.push('fa.imf.recoveryWarehouseRequired');
  if (state.recoveries.some((r) => !((parseAmount(r.qty) ?? 0) > 0))) errors.push('fa.imf.recoveryQtyInvalid');
  if (state.recoveries.some((r) => !((parseAmount(r.unitPrice) ?? -1) >= 0))) errors.push('fa.imf.recoveryPriceInvalid');
  return errors;
}

/** Câmpurile trimise la server: fără materiale gestiunea nu se trimite. */
export const recoveryBody = (state: RecoveryState) => ({
  recoveryWarehouseId: state.recoveries.length === 0 ? null : state.warehouseId,
  recoveries: state.recoveries.map((r) => ({
    itemVariantId: r.itemVariantId,
    qty: decimalOf(parseAmount(r.qty) ?? 0),
    unitPrice: decimalOf(parseAmount(r.unitPrice) ?? 0),
  })),
});

export function disposalErrors(draft: DisposalDraft): DisposalErrorKey[] {
  const errors: DisposalErrorKey[] = [];
  if (draft.date === '') errors.push('fa.mvm.dateRequired');
  if (draft.assets.length === 0) errors.push('fa.mvm.linesRequired');
  if (draft.members.some((m) => m.employeeId === null)) errors.push('fa.pif.memberRequired');
  if (draft.members.filter((m) => m.isChairman).length > 1) errors.push('fa.pif.oneChairman');
  const ids = draft.members.map((m) => m.employeeId).filter((id) => id !== null);
  if (new Set(ids).size !== ids.length) errors.push('fa.pif.duplicateMember');
  errors.push(...recoveryErrors(draft));
  if (draft.kind === 'SHORTAGE') {
    if (draft.assets.some((a) => a.charge.treatment === 0)) errors.push('fa.imf.treatmentRequired');
    const imputed = draft.assets.filter((a) => a.charge.treatment === 1).map((a) => a.charge);
    if (imputed.some((c) => (c.employeeId === null) === (c.partner === null))) errors.push('fa.imf.chargePersonRequired');
    if (imputed.some((c) => !((parseAmount(c.amount) ?? 0) > 0))) errors.push('fa.imf.chargeAmountInvalid');
  }
  if (draft.kind === 'TO_OB' && draft.assets.some((a) => a.inUseItem === null)) errors.push('fa.imf.inUseItemRequired');
  if (draft.kind === 'TO_OB' && !TO_IN_USE_CAUSES.some((c) => c === draft.toInUseCause)) errors.push('fa.imf.toInUseCauseRequired');
  if (draft.kind === 'DONATION' || draft.kind === 'CONTRIBUTION') {
    if (draft.partner === null) errors.push('fa.imf.partnerRequired');
    if (draft.contractRef.trim() === '') errors.push('fa.imf.contractRequired');
  }
  if (draft.kind === 'DONATION' && draft.assets.some((a) => (a.contractValue ?? '').trim() !== '' && !((parseAmount(a.contractValue ?? '') ?? -1) >= 0))) {
    errors.push('fa.imf.contractValueInvalid');
  }
  if (draft.kind === 'CONTRIBUTION') {
    if (!investmentAccountValid(draft.investmentAccountCode)) errors.push('fa.imf.investmentAccountInvalid');
    if (draft.assets.some((a) => !((parseAmount(a.incomeAmount) ?? -1) >= 0))) errors.push('fa.imf.contributionValueInvalid');
  }
  return errors;
}

/**
 * Fișele donației cu valoarea din contract diferită de valoarea netă contabilă (răspunsul 4 al expertului contabil): cheltuiala și baza creditului fiscal
 * rămân valoarea netă, deci diferența se semnalează. Numai comparație, fără calcule.
 */
export function contractMismatches(
  lines: readonly { readonly id: number; readonly inventoryNumber: string; readonly contractValue?: string | null }[],
  books: readonly DisposalBook[],
): string[] {
  return lines
    .filter((l) => {
      const net = bookOf(books, l.id, 'BOOK')?.netValue;
      return l.contractValue != null && net != null && l.contractValue !== net;
    })
    .map((l) => l.inventoryNumber);
}

/** Valoarea unui regim al liniei (null dacă linia nu are regimul sau valorile nu sunt vizibile). */
export const bookOf = (books: readonly DisposalBook[], lineId: number, book: string) => books.find((b) => b.lineId === lineId && b.bookCode === book);

/** Casarea și trecerea în OB se validează cu comisia (președinte) și aprobarea șefului administrativ (65620). */
/** Motivele trecerii în OB, în ordinea din ecran: nota merge pe 603, iar la eroarea din exercițiile anterioare pe 1174. */
export const TO_IN_USE_CAUSES = [1, 2, 3] as const;

export const needsApproval = (kind: string) => kind === 'SCRAP' || kind === 'TO_OB';

export const disposalKeys = {
  all: ['fixed-assets', 'disposals'] as const,
  list: (status: number | undefined) => ['fixed-assets', 'disposals', 'list', status ?? 0] as const,
  detail: (id: number) => ['fixed-assets', 'disposals', 'detail', id] as const,
};

export function useDisposals(status: number | undefined) {
  return useQuery({
    queryKey: disposalKeys.list(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/disposals', {
          params: { query: status === undefined ? {} : { status } },
          signal,
        }),
      ),
  });
}

export function useDisposal(id: number | undefined) {
  return useQuery({
    queryKey: disposalKeys.detail(id ?? 0),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/disposals/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

const text = (value: string) => (value.trim() === '' ? null : value.trim());

const body = (d: DisposalDraft) => ({
  documentDate: d.date,
  reasonId: d.reasonId,
  partnerId: d.kind === 'DONATION' || d.kind === 'CONTRIBUTION' ? (d.partner?.id ?? null) : null,
  notes: text(d.notes),
  contractRef: text(d.contractRef),
  isSponsorship: d.kind === 'DONATION' && d.isSponsorship,
  investmentAccountCode: d.kind === 'CONTRIBUTION' ? text(d.investmentAccountCode) : null,
  toInUseCause: d.kind === 'TO_OB' ? d.toInUseCause : null,
  lines: d.assets.map((a) => ({
    assetId: a.id,
    incomeAmount: d.kind === 'CONTRIBUTION' ? decimalOrNull(parseAmount(a.incomeAmount)) : null,
    sourceLineId: null,
    conditionNote: hasCondition(d.kind) ? text(a.conditionNote ?? '') : null,
    contractValue: d.kind === 'DONATION' ? decimalOrNull(parseAmount(a.contractValue ?? '')) : null,
  })),
  members: d.members.map((m) => ({ employeeId: m.employeeId ?? 0, isChairman: m.isChairman, role: text(m.role) })),
  ...recoveryBody(d),
  inUseItems: d.kind !== 'TO_OB' ? [] : d.assets.filter((a) => a.inUseItem !== null).map((a) => ({ assetId: a.id, itemId: a.inUseItem?.id ?? 0 })),
  charges:
    d.kind !== 'SHORTAGE'
      ? []
      : d.assets
          .filter((a) => a.charge.treatment > 0)
          .map((a) => {
            const imputed = a.charge.treatment === 1;
            return {
              assetId: a.id,
              treatment: a.charge.treatment,
              employeeId: imputed ? a.charge.employeeId : null,
              partnerId: imputed ? (a.charge.partner?.id ?? null) : null,
              amount: imputed ? decimalOrNull(parseAmount(a.charge.amount)) : null,
              dueDate: imputed && a.charge.dueDate !== '' ? a.charge.dueDate : null,
              decisionRef: imputed ? text(a.charge.decisionRef) : null,
              isCalamity: a.charge.treatment === 2 && a.charge.isCalamity,
            };
          }),
});

export function useRecoveryWarehouses(enabled: boolean) {
  return useQuery({
    queryKey: ['fixed-assets', 'disposals', 'recovery-warehouses'] as const,
    enabled,
    staleTime: 60_000,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/disposals/recovery-warehouses', { signal })),
  });
}

export async function searchRecoveryVariants(search: string): Promise<RecoveryVariant[]> {
  return unwrap(await api.GET('/api/fixed-assets/disposals/recovery-variants', { params: { query: { search } } }));
}

/** Lipsa cu cel puțin o fișă imputată cu sumă: are decizie de imputare tipărită (macheta m5-04; plan 5.1, E15). */
export const hasImputedCharge = (document: Pick<Disposal, 'charges'>) => (document.charges ?? []).some((c) => c.treatment === 1 && Number(c.amount ?? 0) > 0);
export const chargeDecisionPath = (id: number) => `/api/fixed-assets/disposals/${String(id)}/charge-decision`;

export const disposalApi = {
  create: async (d: DisposalDraft) =>
    unwrap(
      await api.POST('/api/fixed-assets/disposals', {
        body: { transactionTypeId: d.transactionTypeId ?? 0, ...body(d) },
      }),
    ),
  save: async (id: number, d: DisposalDraft, rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/disposals/{id}', {
        params: { path: { id } },
        body: { id, ...body(d), rowVersion },
      }),
    ),
  approve: async (id: number, approve: boolean, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/disposals/{id}/approve', {
        params: { path: { id } },
        body: { id, approve, rowVersion },
      }),
    ),
  validate: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/disposals/{id}/validate', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  reverse: async (id: number, rowVersion: string, reason: string, reversalDate: string | null) =>
    unwrap(await api.POST('/api/fixed-assets/disposals/{id}/reverse', { params: { path: { id } }, body: { id, reason, reversalDate, rowVersion } })),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/disposals/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
};
