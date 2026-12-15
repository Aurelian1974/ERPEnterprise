import { decimalOf } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import { fileToBase64, saveBlob } from '../api/download';
import type { components } from '../api/schema';

// Predarea la plecare (02.15 M6 3.5; pasul M6.6; ecranul m6-04): lista, fișa, deschiderea, rezolvarea pozițiilor cu documentul generat, închiderea.

type S = components['schemas'];
export type Handover = S['EmployeeHandoverDto'];
export type HandoverItem = S['EmployeeHandoverItemDto'];
export type HandoverListItem = S['EmployeeHandoverListItemDto'];
export type HandoverAttachment = S['HandoverAttachmentDto'];
export type MinimumWage = S['MinimumGrossWageDto'];

/** Temeiul reținerii din salariu (plan 5.3, punctul 1, D1): 1 acordul scris (plafon 5 salarii minime), 2 titlul executoriu, 3 fără reținere. */
export const WITHHOLDING_BASES = [1, 2, 3] as const;

export const RESOLUTIONS = [1, 2, 3, 4, 5] as const;
export type Resolution = (typeof RESOLUTIONS)[number];

/** Documentul care rezolvă poziția: ruta de creare, tranzacția și tipul documentului legat (M6 3.5). */
export interface DocumentPlan {
  readonly target: 'transfer' | 'operation' | 'disposal';
  readonly transactionCode: string;
  readonly documentType: string;
  /** Restituirea și rămânerea pe locație cer locația (de depozitare, la restituire). */
  readonly needsLocation: boolean;
}

/** Rezolvările permise: bunurile terților (BT, M7.7b) doar predate succesorului, restituite proprietarului sau rămase pe locație, fără document generat. */
export const resolutionsFor = (kind: string): readonly Resolution[] => (kind === 'BT' ? [1, 2, 3] : RESOLUTIONS);

/** Bunul terților nu are document: rezolvarea se notează direct, iar restituirea se face din ecranul Bunurile terților. */
export const isThirdParty = (kind: string) => kind === 'BT';

export function documentPlan(kind: string, resolution: Resolution): DocumentPlan {
  if (kind === 'MF') {
    if (resolution === 4) return { target: 'disposal', transactionCode: 'IMF-LIP', documentType: 'FixedAssets.AssetDisposal', needsLocation: false };
    if (resolution === 5) return { target: 'disposal', transactionCode: 'IMF-CAS', documentType: 'FixedAssets.AssetDisposal', needsLocation: false };
    return { target: 'transfer', transactionCode: 'BMF-MAN', documentType: 'FixedAssets.AssetTransfer', needsLocation: resolution !== 1 };
  }
  switch (resolution) {
    case 2:
      return { target: 'operation', transactionCode: 'OBR-MAN', documentType: 'FixedAssets.InUseReturn', needsLocation: true };
    case 4:
      return { target: 'operation', transactionCode: 'OBC-LIP', documentType: 'FixedAssets.InUseWriteOff', needsLocation: false };
    case 5:
      return { target: 'operation', transactionCode: 'OBC-MAN', documentType: 'FixedAssets.InUseWriteOff', needsLocation: false };
    default:
      return { target: 'operation', transactionCode: 'OBT-MAN', documentType: 'FixedAssets.InUseTransfer', needsLocation: resolution === 3 };
  }
}

/** Locațiile oferite rezolvării: restituirea (2) merge numai la o locație de depozitare a bunurilor folosite, la mijloace fixe și la obiecte de inventar. */
export const locationsFor = <L extends { readonly isInUseStorage?: boolean }>(resolution: Resolution, locations: readonly L[]): readonly L[] =>
  resolution === 2 ? locations.filter((l) => l.isInUseStorage === true) : locations;

/** Ruta ecranului documentului legat. */
export function documentLink(type: string | null, id: number | null): string | undefined {
  if (type === null || id === null) return undefined;
  switch (type) {
    case 'FixedAssets.AssetTransfer':
      return `/mijloace-fixe/bonuri-miscare?id=${String(id)}`;
    case 'FixedAssets.AssetDisposal':
      return `/mijloace-fixe/iesiri?id=${String(id)}`;
    default:
      return `/mijloace-fixe/miscari-folosinta?id=${String(id)}`;
  }
}

export const handoverKeys = {
  all: ['fixed-assets', 'handovers'] as const,
  list: (status: number | undefined) => ['fixed-assets', 'handovers', 'list', status ?? 0] as const,
  one: (id: number) => ['fixed-assets', 'handovers', 'one', id] as const,
  attachments: (id: number) => ['fixed-assets', 'handovers', 'one', id, 'attachments'] as const,
  wages: ['fixed-assets', 'minimum-wages'] as const,
};

export function useHandovers(status: number | undefined) {
  return useQuery({
    queryKey: handoverKeys.list(status),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/handovers', {
          params: { query: status === undefined ? {} : { status } },
          signal,
        }),
      ),
  });
}

export function useHandover(id: number | undefined) {
  return useQuery({
    queryKey: handoverKeys.one(id ?? 0),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/handovers/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useHandoverAttachments(id: number) {
  return useQuery({
    queryKey: handoverKeys.attachments(id),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/handovers/{id}/attachments', { params: { path: { id } }, signal })),
  });
}

export function useMinimumWages() {
  return useQuery({
    queryKey: handoverKeys.wages,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/minimum-wages', { signal })),
  });
}

export interface GenerateContext {
  readonly transactionId: number;
  readonly date: string;
  readonly employeeId: number;
  readonly successorId: number | null;
  readonly locationId: number | null;
}

export const handoverApi = {
  open: async (employeeId: number, leaveDate: string, successorEmployeeId: number | null, notes: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/handovers', {
        body: { employeeId, leaveDate, successorEmployeeId, notes: notes.trim() === '' ? null : notes.trim() },
      }),
    ),
  resolve: async (id: number, itemId: number, resolution: number | null, documentType: string | null, documentId: number | null, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/handovers/{id}/resolve', {
        params: { path: { id } },
        body: { id, itemId, resolution, documentType, documentId, rowVersion },
      }),
    ),
  close: async (id: number, rowVersion: string, withholdingBasis: number | null) =>
    unwrap(
      await api.POST('/api/fixed-assets/handovers/{id}/close', {
        params: { path: { id } },
        body: { id, rowVersion, withholdingBasis },
      }),
    ),
  attach: async (id: number, file: File) =>
    unwrap(
      await api.POST('/api/fixed-assets/handovers/{id}/attachments', {
        params: { path: { id } },
        body: { id, fileName: file.name, content: await fileToBase64(file) },
      }),
    ),
  download: async (id: number, attachment: HandoverAttachment) => {
    const blob = unwrap(
      await api.GET('/api/fixed-assets/handovers/{id}/attachments/{attachmentId}', {
        params: { path: { id, attachmentId: attachment.id } },
        parseAs: 'blob',
      }),
    );
    saveBlob(blob, attachment.fileName);
  },
  addWage: async (validFrom: string, amount: number, legalReference: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/minimum-wages', {
        body: { validFrom, amount: decimalOf(amount), legalReference: legalReference.trim() },
      }),
    ),
  /** Adaugă bunurile primite de persoană după deschidere (o dare ulterioară), fără anularea predării; întoarce numărul pozițiilor adăugate. */
  refresh: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/handovers/{id}/refresh', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/handovers/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  /** Creează ciorna documentului care rezolvă poziția, precompletată; se completează și se validează în ecranul ei. Întoarce Id-ul. */
  generate: async (item: HandoverItem, resolution: Resolution, c: GenerateContext): Promise<number> => {
    const plan = documentPlan(item.kind, resolution);
    const notes = 'Predare la plecare';
    if (plan.target === 'transfer') {
      const toSuccessor = resolution === 1 ? c.successorId : null;
      return (
        await unwrap(
          await api.POST('/api/fixed-assets/transfers', {
            body: {
              transactionTypeId: c.transactionId,
              documentDate: c.date,
              reasonId: null,
              fromEmployeeId: c.employeeId,
              toEmployeeId: toSuccessor,
              notes,
              lines: [{ assetId: item.assetId ?? 0, locationId: c.locationId, responsibleEmployeeId: toSuccessor, costCenterId: null, departmentId: null }],
            },
          }),
        )
      ).id;
    }
    if (plan.target === 'disposal') {
      return (
        await unwrap(
          await api.POST('/api/fixed-assets/disposals', {
            body: {
              transactionTypeId: c.transactionId,
              documentDate: c.date,
              reasonId: null,
              partnerId: null,
              notes,
              lines: [{ assetId: item.assetId ?? 0 }],
              members: null,
              isSponsorship: false,
            },
          }),
        )
      ).id;
    }
    return (
      await unwrap(
        await api.POST('/api/fixed-assets/in-use/operations', {
          body: {
            transactionTypeId: c.transactionId,
            documentDate: c.date,
            reason: notes,
            notes: null,
            lines: [
              {
                lineNumber: 1,
                inUseRecordId: item.inUseRecordId ?? 0,
                quantity: decimalOf(Number(item.quantity)),
                toEmployeeId: resolution === 1 ? c.successorId : null,
                toLocationId: plan.needsLocation ? c.locationId : null,
                condition: resolution === 2 ? 1 : null,
                treatment: resolution === 4 ? 1 : null,
                chargeEmployeeId: resolution === 4 ? c.employeeId : null,
              },
            ],
          },
        }),
      )
    ).id;
  },
};
