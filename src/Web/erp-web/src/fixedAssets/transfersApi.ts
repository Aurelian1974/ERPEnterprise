import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';

// Mijloace fixe › bonul de miscare (02.15 M4 3.1; macheta m4-01; pasul M4.1): lista, ciorna, validarea, primirea pe linie si stornarea.

type S = components['schemas'];
export type TransferListItem = S['AssetTransferListItemDto'];
export type Transfer = S['AssetTransferDto'];
export type TransferLine = S['AssetTransferLineDto'];
export type TransferCandidate = S['TransferCandidateDto'];

export const TRANSFER_DOCUMENT_TYPE = 'FixedAssets.AssetTransfer';

/** Starile documentelor M4: 1 ciorna, 3 validat, 8 stornat, 9 anulat. */
export const OPERATION_STATUSES = [1, 3, 8, 9] as const;
export const operationPill = (status: number) => (status === 3 ? 'pill ok' : status === 1 ? 'pill warn' : 'pill off');
export const operationStatusKey = (status: number) => `fa.op.status.${status}` as TextKey;

/** Locul nou al unei fise (id-urile alese) si locul vechi, pentru afisare. */
export interface TransferLineDraft {
  readonly assetId: number;
  readonly inventoryNumber: string;
  readonly name: string;
  readonly from: string;
  readonly locationId: number | null;
  readonly responsibleEmployeeId: number | null;
  readonly costCenterId: number | null;
  readonly departmentId: number | null;
  /** Gestiunea de mijloace fixe (M4.1b): segmentul analiticului cand firma tine analitice pe gestiune. */
  readonly custodyId: number | null;
}

export interface TransferDraft {
  readonly transactionTypeId: number | null;
  readonly date: string;
  readonly reasonId: number | null;
  readonly fromEmployeeId: number | null;
  readonly toEmployeeId: number | null;
  readonly notes: string;
  readonly lines: readonly TransferLineDraft[];
}

export type TransferErrorKey = 'fa.bmf.transactionRequired' | 'fa.bmf.dateRequired' | 'fa.bmf.linesRequired';

/** Erorile de forma; locul identic (65404), starea fisei si luna amortizata le verifica serverul la validare. */
export function transferErrors(draft: TransferDraft): TransferErrorKey[] {
  const errors: TransferErrorKey[] = [];
  if (draft.transactionTypeId === null) {
    errors.push('fa.bmf.transactionRequired');
  }
  if (draft.date === '') {
    errors.push('fa.bmf.dateRequired');
  }
  if (draft.lines.length === 0) {
    errors.push('fa.bmf.linesRequired');
  }
  return errors;
}

/** „Aplică același loc nou pe toate liniile”: locatia, responsabilul si centrul de cost ale primei linii; departamentul ramane al fiecarei fise. */
export function applyPlaceToAll(lines: readonly TransferLineDraft[]): TransferLineDraft[] {
  const first = lines[0];
  if (first === undefined) {
    return [];
  }
  return lines.map((l) => ({
    ...l,
    locationId: first.locationId,
    responsibleEmployeeId: first.responsibleEmployeeId,
    costCenterId: first.costCenterId,
    custodyId: first.custodyId,
  }));
}

/** Adauga fisele din selectia in masa, fara dubluri; locul nou porneste de la cel curent. */
export function addCandidates(
  lines: readonly TransferLineDraft[],
  candidates: readonly TransferCandidate[],
  describe: (c: TransferCandidate) => string,
): TransferLineDraft[] {
  const present = new Set(lines.map((l) => l.assetId));
  return [
    ...lines,
    ...candidates
      .filter((c) => !present.has(c.assetId))
      .map((c) => ({
        assetId: c.assetId,
        inventoryNumber: c.inventoryNumber,
        name: c.name,
        from: describe(c),
        locationId: c.locationId ?? null,
        responsibleEmployeeId: c.responsibleEmployeeId ?? null,
        costCenterId: c.costCenterId ?? null,
        departmentId: c.departmentId ?? null,
        custodyId: c.custodyId ?? null,
      })),
  ];
}

/** Fisa unei etichete scanate pe bon: id-ul, sau cheia erorii (nu e pe bon / deja primita). Numarul se compara fara majuscule. */
export function scannedLine(lines: readonly TransferLine[], scanned: string): { assetId: number } | { error: TextKey } {
  const key = scanned.trim().toUpperCase();
  const line = lines.find((l) => (l.inventoryNumber ?? '').toUpperCase() === key);
  if (line === undefined) {
    return { error: 'fa.bmf.scanUnknown' };
  }
  return line.receivedAt == null ? { assetId: line.assetId } : { error: 'fa.bmf.scanDone' };
}

export const transferKeys = {
  all: ['fixed-assets', 'transfers'] as const,
  list: (status: number | undefined, unconfirmed: boolean) => ['fixed-assets', 'transfers', 'list', status ?? 0, unconfirmed] as const,
  detail: (id: number) => ['fixed-assets', 'transfers', 'detail', id] as const,
};

export function useTransfers(status: number | undefined, unconfirmed: boolean) {
  return useQuery({
    queryKey: transferKeys.list(status, unconfirmed),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/transfers', {
          params: { query: { ...(status === undefined ? {} : { status }), ...(unconfirmed ? { unconfirmed } : {}) } },
          signal,
        }),
      ),
  });
}

export function useTransfer(id: number | undefined) {
  return useQuery({
    queryKey: transferKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/transfers/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

const lineBody = (l: TransferLineDraft) => ({
  assetId: l.assetId,
  locationId: l.locationId,
  responsibleEmployeeId: l.responsibleEmployeeId,
  costCenterId: l.costCenterId,
  departmentId: l.departmentId,
  custodyId: l.custodyId,
});

export const transferApi = {
  candidates: async (date: string, employeeId: number | null, locationId: number | null, assetId: number | null = null) =>
    unwrap(
      await api.GET('/api/fixed-assets/transfers/candidates', {
        params: {
          query: {
            date,
            ...(employeeId === null ? {} : { employeeId }),
            ...(locationId === null ? {} : { locationId }),
            ...(assetId === null ? {} : { assetId }),
          },
        },
      }),
    ),
  findAsset: async (search: string) =>
    unwrap(await api.GET('/api/fixed-assets/assets', { params: { query: { Search: search, Scope: 1, Page: 1, PageSize: 20 } } })),
  create: async (draft: TransferDraft) =>
    unwrap(
      await api.POST('/api/fixed-assets/transfers', {
        body: {
          transactionTypeId: draft.transactionTypeId ?? 0,
          documentDate: draft.date,
          reasonId: draft.reasonId,
          fromEmployeeId: draft.fromEmployeeId,
          toEmployeeId: draft.toEmployeeId,
          notes: draft.notes.trim() === '' ? null : draft.notes.trim(),
          lines: draft.lines.map(lineBody),
        },
      }),
    ),
  save: async (id: number, draft: TransferDraft, rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/transfers/{id}', {
        params: { path: { id } },
        body: {
          id,
          documentDate: draft.date,
          reasonId: draft.reasonId,
          fromEmployeeId: draft.fromEmployeeId,
          toEmployeeId: draft.toEmployeeId,
          notes: draft.notes.trim() === '' ? null : draft.notes.trim(),
          lines: draft.lines.map(lineBody),
          rowVersion,
        },
      }),
    ),
  validate: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/transfers/{id}/validate', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  receipt: async (id: number, assetIds: readonly number[] | null, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/transfers/{id}/receipt', {
        params: { path: { id } },
        body: { id, assetIds: assetIds === null ? null : [...assetIds], rowVersion },
      }),
    ),
  reverse: async (id: number, rowVersion: string, reason: string, reversalDate: string | null) =>
    unwrap(
      await api.POST('/api/fixed-assets/transfers/{id}/reverse', {
        params: { path: { id } },
        body: { id, reason, reversalDate, rowVersion },
      }),
    ),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/transfers/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
};
