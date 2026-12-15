import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { requestNumber, requestNumberOrNull } from '../format/money';
import type { BookDraft } from './BookParts';

// Mijloace fixe › documentele M2 (02.15 M2 3.3–3.6, 11; machetele m2-03 coada, m2-04 intrarea, m2-05 investitia in curs, m2-06 PIF-ul; pasul M2.7b).
// Sumele vin calculate de server; ecranele doar le afiseaza (fara calcule monetare in client).

type S = components['schemas'];
export type DocumentLookups = S['FixedAssetDocumentLookupsDto'];
export type FaTransaction = S['FaTransactionDto'];
export type IntakeListItem = S['AssetIntakeListItemDto'];
export type Intake = S['AssetIntakeDto'];
export type IntakeLine = S['AssetIntakeLineDto'];
export type IntakeLineInput = S['AssetIntakeLineInput'];
export type IntakeLineDetail = S['AssetIntakeLineDetailInput'];
export type SaveIntakeBody = S['SaveAssetIntake'];
export type PendingLine = S['PendingAssetIntakeDto'];
export type PendingPick = S['PendingAssetLineInput'];
export type CommissioningListItem = S['AssetCommissioningListItemDto'];
export type Commissioning = S['AssetCommissioningDto'];
export type GenerationPick = S['GenerationPick'];
export type ConstructionListItem = S['ConstructionListItemDto'];
export type Construction = S['ConstructionDto'];
export type ConstructionCost = S['ConstructionCostDto'];
export type SettlementLine = S['ConstructionSettlementLineInput'];
export type ConstructionStockIssue = S['ConstructionStockIssueDto'];

export const DocumentTypes = {
  intake: 'FixedAssets.AssetIntake',
  commissioning: 'FixedAssets.AssetCommissioning',
  construction: 'FixedAssets.ConstructionInProgress',
} as const;

/** Comportamentele intrarilor fara sursa (formularul complet); celelalte se genereaza din sursa si se completeaza pe loc. */
export const MANUAL_INTAKE_BEHAVIORS: readonly string[] = ['Intake.OwnProduction', 'Intake.Contribution', 'Intake.Donation', 'Intake.FinanceLease'];
export const GENERATED_INTAKE_BEHAVIORS: readonly string[] = [
  'Intake.FromSupplierInvoice',
  'Intake.FromReceipt',
  'Intake.FromConstruction',
  'Intake.CountSurplus',
  'Intake.IntraGroup',
];
export const INTRA_GROUP_BEHAVIOR = 'Intake.IntraGroup';

export type GroupTransferLife = components['schemas']['GroupTransferLifeDto'];

/** Durata pe regimurile ciornei MFI-GRP: rămasă la vânzător (pe regimul cu același profil, dacă o are) sau întreagă, propusă de grupa primitorului. */
export function applyGroupLives(
  books: readonly (readonly BookDraft[])[],
  lineNumbers: readonly number[],
  lives: readonly GroupTransferLife[],
  fromSeller: boolean,
): BookDraft[][] {
  return books.map((lineBooks, i) =>
    lineBooks.map((b) => {
      const life = lives.find((l) => l.lineNumber === lineNumbers[i] && l.bookCode === b.bookCode);
      if (life === undefined) return b;
      const months =
        fromSeller && life.depreciationProfileId === b.profileId && life.sellerRemainingMonths !== null ? life.sellerRemainingMonths : life.groupMonths;
      return { ...b, life: String(months) };
    }),
  );
}

/** Starea documentelor M2: 1 ciorna, 2 validat, 3 stornat, 4 anulat. */
export const documentPill = (status: number) => (status === 2 ? 'pill ok' : status === 1 ? 'pill warn' : 'pill off');

export const faDocumentKeys = {
  lookups: ['fixed-assets', 'document-lookups'] as const,
  intakes: ['fixed-assets', 'intakes'] as const,
  intakeList: (status: number | undefined) => ['fixed-assets', 'intakes', 'list', status ?? 0] as const,
  intake: (id: number) => ['fixed-assets', 'intakes', 'detail', id] as const,
  pending: ['fixed-assets', 'pending-intakes'] as const,
  commissionings: ['fixed-assets', 'commissionings'] as const,
  commissioningList: (status: number | undefined) => ['fixed-assets', 'commissionings', 'list', status ?? 0] as const,
  commissioning: (id: number) => ['fixed-assets', 'commissionings', 'detail', id] as const,
  constructions: ['fixed-assets', 'constructions'] as const,
  constructionList: (status: number | undefined) => ['fixed-assets', 'constructions', 'list', status ?? 0] as const,
  construction: (id: number) => ['fixed-assets', 'constructions', 'detail', id] as const,
  constructionStockIssues: (id: number) => ['fixed-assets', 'constructions', 'stock-issues', id] as const,
};

export function useDocumentLookups() {
  return useQuery({
    queryKey: faDocumentKeys.lookups,
    staleTime: 5 * 60_000,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/document-lookups', { signal })),
  });
}

export function useIntakes(status: number | undefined) {
  return useQuery({
    queryKey: faDocumentKeys.intakeList(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/intakes', { params: { query: status === undefined ? {} : { status } }, signal })),
  });
}

/** Duratele de ales pe ciorna MFI-GRP (a grupei și cea rămasă la vânzător). */
export function useGroupTransferLives(id: number, enabled: boolean) {
  return useQuery({
    queryKey: [...faDocumentKeys.intake(id), 'group-lives'] as const,
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/intakes/{id}/group-transfer-lives', { params: { path: { id } }, signal })),
  });
}

/** Fisa vanzatorului pentru liniile unei intrari MFI-GRP (plan 5.1, E13). */
export function useGroupTransferOrigin(id: number, enabled: boolean) {
  return useQuery({
    queryKey: [...faDocumentKeys.intake(id), 'group-origin'] as const,
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/intakes/{id}/group-transfer-origin', { params: { path: { id } }, signal })),
  });
}

/** Liniile facturilor de grup legate de MFI-GRP (coada si factura din Achizitii; plan 5.1, E13). */
export function useGroupInvoiceMatches(invoiceId: number | undefined, enabled = true) {
  return useQuery({
    queryKey: [...faDocumentKeys.pending, 'group-matches', invoiceId ?? 0] as const,
    enabled,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/group-invoice-matches', {
          params: { query: invoiceId === undefined ? {} : { invoiceId } },
          signal,
        }),
      ),
  });
}

export function useIntake(id: number | undefined) {
  return useQuery({
    queryKey: faDocumentKeys.intake(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/intakes/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function usePendingIntakes() {
  return useQuery({ queryKey: faDocumentKeys.pending, queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/pending-intakes', { signal })) });
}

export function useCommissionings(status: number | undefined) {
  return useQuery({
    queryKey: faDocumentKeys.commissioningList(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/fixed-assets/commissionings', { params: { query: status === undefined ? {} : { status } }, signal })),
  });
}

export function useCommissioning(id: number | undefined) {
  return useQuery({
    queryKey: faDocumentKeys.commissioning(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/commissionings/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useConstructions(status: number | undefined) {
  return useQuery({
    queryKey: faDocumentKeys.constructionList(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/fixed-assets/constructions', { params: { query: status === undefined ? {} : { status } }, signal })),
  });
}

export function useConstruction(id: number | undefined) {
  return useQuery({
    queryKey: faDocumentKeys.construction(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/constructions/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Liniile de investitie ale bonurilor de consum de pe proiectul investitiei, cu ce a ramas de adaugat (INC-BC, M2.5b). */
export function useConstructionStockIssues(id: number) {
  return useQuery({
    queryKey: faDocumentKeys.constructionStockIssues(id),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/constructions/{id}/stock-issues', { params: { path: { id } }, signal })),
  });
}

const version = (rowVersion: string) => ({ rowVersion });

export const faDocumentApi = {
  async saveIntake(body: SaveIntakeBody) {
    return body.id == null
      ? unwrap(await api.POST('/api/fixed-assets/intakes', { body }))
      : unwrap(await api.PUT('/api/fixed-assets/intakes/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveIntakeDetails(id: number, body: Omit<S['SaveAssetIntakeDetails'], 'id'>) {
    return unwrap(await api.PUT('/api/fixed-assets/intakes/{id}/details', { params: { path: { id } }, body: { ...body, id } }));
  },
  async validateIntake(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/fixed-assets/intakes/{id}/validate', { params: { path: { id } }, body: { id, ...version(rowVersion) } }));
  },
  async reverseIntake(id: number, rowVersion: string, reason: string, reversalDate: string | null) {
    return unwrap(await api.POST('/api/fixed-assets/intakes/{id}/reverse', { params: { path: { id } }, body: { id, reason, reversalDate, rowVersion } }));
  },
  async cancelIntake(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/fixed-assets/intakes/{id}/cancel', { params: { path: { id } }, body: { id, ...version(rowVersion) } }));
  },
  async generateFromQueue(body: S['GenerateAssetIntakesFromInvoices']) {
    return unwrap(await api.POST('/api/fixed-assets/pending-intakes/generate', { body }));
  },
  async releasePending(invoiceId: number, invoiceLineId: number, reason: string) {
    return unwrap(await api.POST('/api/fixed-assets/pending-intakes/release', { body: { invoiceId, invoiceLineId, reason } }));
  },
  async generateCommissioning(body: S['GenerateAssetCommissioning']) {
    return unwrap(await api.POST('/api/fixed-assets/commissionings', { body }));
  },
  async saveCommissioning(id: number, body: Omit<S['SaveAssetCommissioning'], 'id'>) {
    return unwrap(await api.PUT('/api/fixed-assets/commissionings/{id}', { params: { path: { id } }, body: { ...body, id } }));
  },
  async validateCommissioning(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/fixed-assets/commissionings/{id}/validate', { params: { path: { id } }, body: { id, ...version(rowVersion) } }));
  },
  async reverseCommissioning(id: number, rowVersion: string, reason: string, reversalDate: string | null) {
    return unwrap(
      await api.POST('/api/fixed-assets/commissionings/{id}/reverse', { params: { path: { id } }, body: { id, reason, reversalDate, rowVersion } }),
    );
  },
  async cancelCommissioning(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/fixed-assets/commissionings/{id}/cancel', { params: { path: { id } }, body: { id, ...version(rowVersion) } }));
  },
  async saveConstruction(body: S['SaveConstruction']) {
    return body.id == null
      ? unwrap(await api.POST('/api/fixed-assets/constructions', { body }))
      : unwrap(await api.PUT('/api/fixed-assets/constructions/{id}', { params: { path: { id: body.id } }, body }));
  },
  async cancelConstruction(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/fixed-assets/constructions/{id}/cancel', { params: { path: { id } }, body: { id, ...version(rowVersion) } }));
  },
  async addLabor(body: S['AddConstructionLabor']) {
    return unwrap(await api.POST('/api/fixed-assets/constructions/{id}/labor', { params: { path: { id: body.constructionId } }, body }));
  },
  async addInvoices(body: S['AddInvoicesToConstruction']) {
    return unwrap(await api.POST('/api/fixed-assets/constructions/{id}/invoices', { params: { path: { id: body.constructionId } }, body }));
  },
  async addInterest(body: S['AddConstructionInterest']) {
    return unwrap(await api.POST('/api/fixed-assets/constructions/{id}/interest', { params: { path: { id: body.constructionId } }, body }));
  },
  async addStockIssues(body: S['AddStockIssuesToConstruction']) {
    return unwrap(await api.POST('/api/fixed-assets/constructions/{id}/stock-issues', { params: { path: { id: body.constructionId } }, body }));
  },
  async reverseCost(costId: number, reason: string, reversalDate: string | null) {
    return unwrap(
      await api.POST('/api/fixed-assets/construction-costs/{costId}/reverse', { params: { path: { costId } }, body: { costId, reason, reversalDate } }),
    );
  },
  async settle(body: S['SettleConstruction']) {
    return unwrap(await api.POST('/api/fixed-assets/constructions/{id}/settle', { params: { path: { id: body.constructionId } }, body }));
  },
};

/** Liniile ciornei generate ca detalii editabile (valorile si sursele raman pe server). */
export const detailsOf = (intake: Intake): IntakeLineDetail[] =>
  intake.lines.map((l) => ({
    lineNumber: l.lineNumber,
    name: l.name,
    assetGroupId: l.assetGroupId,
    classificationId: l.classificationId,
    locationId: l.locationId,
    responsibleEmployeeId: l.responsibleEmployeeId,
    costCenterId: l.costCenterId,
    departmentId: l.departmentId,
    custodyId: l.custodyId ?? null,
    serialNumber: l.serialNumber,
    manufactureYear: l.manufactureYear,
    warrantyUntil: l.warrantyUntil,
    notes: l.notes,
    books: l.books.map((b) => ({
      bookCode: b.bookCode,
      depreciationProfileId: b.depreciationProfileId,
      usefulLifeMonths: b.usefulLifeMonths,
      lifeReasonId: b.lifeReasonId,
      priorDepreciationMonths: b.priorDepreciationMonths,
      priorAccumulatedDepreciation: requestNumber(b.priorAccumulatedDepreciation),
      salvageValue: requestNumber(b.salvageValue),
      unitsTotal: requestNumberOrNull(b.unitsTotal),
    })),
  }));

/** Liniile ciornei manuale ca linii de formular (o fisa pe linie; bucatile s-au desfacut la salvare). */
export const inputsOf = (intake: Intake): IntakeLineInput[] =>
  intake.lines.map((l) => ({
    name: l.name,
    assetGroupId: l.assetGroupId,
    classificationId: l.classificationId,
    intakeValue: requestNumber(l.intakeValue),
    pieces: 1,
    nonDeductibleVat: requestNumber(l.nonDeductibleVat),
    additionalCost: requestNumber(l.additionalCost),
    itemId: l.itemId,
    itemVariantId: l.itemVariantId,
    locationId: l.locationId,
    responsibleEmployeeId: l.responsibleEmployeeId,
    costCenterId: l.costCenterId,
    departmentId: l.departmentId,
    serialNumber: l.serialNumber,
    manufactureYear: l.manufactureYear,
    warrantyUntil: l.warrantyUntil,
    parentLineNumber: l.parentLineNumber,
    supplierPartnerId: l.supplierPartnerId,
    notes: l.notes,
    books: null,
    custodyId: l.custodyId ?? null,
  }));

/** Cate bucati se pot genera dintr-o linie a cozii: doar rest intreg (o fisa pe bucata). */
export const wholePieces = (remaining: string) => {
  const pieces = Number(remaining);
  return Number.isInteger(pieces) && pieces > 0 ? pieces : 0;
};
