import { decimalOf } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { downloadFile, fileToBase64 } from '../api/download';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { recoveryBody, recoveryErrors, type RecoveryDraft, type RecoveryErrorKey } from './disposalsApi';

// Mijloace fixe › Obiecte de inventar (02.15 M6; machetele m6-01, m6-02; pasul M6.1): pozițiile în folosință și darea în folosință (OBF).

type S = components['schemas'];
export type InUseRecordRow = S['InUseRecordRow'];
export type InUseRecordPage = S['InUseRecordPage'];
export type InUseIssue = S['InUseIssueDto'];
export type InUseIssueLine = S['InUseIssueLineDto'];
export type InUseIssueListItem = S['InUseIssueListItemDto'];
export type InUseItemOption = S['InUseItemOption'];

export const IN_USE_DOCUMENT_TYPE = 'FixedAssets.InUseIssue';
export const IN_USE_OPENING_BEHAVIOR = 'InUse.OpeningBalance';
export const IN_USE_PAGE_SIZE = 100;

export interface InUseFilters {
  readonly atDate: string;
  readonly employeeId: number | null;
  readonly locationId: number | null;
  readonly search: string;
  readonly skip: number;
}

export interface InUseLineDraft {
  readonly lineNumber: number;
  readonly sourceLineId: number | null;
  readonly itemId: number | null;
  readonly itemLabel: string;
  readonly quantity: string;
  readonly unitValue: string;
  readonly employeeId: number | null;
  readonly locationId: number | null;
  readonly costCenterId: number | null;
  /** Data darii de pe rand (preluarea initiala, coloana DataDarii); pastrata la salvare, fara camp in ecran. */
  readonly placedOn?: string | null;
}

export interface InUseDraft {
  readonly date: string;
  readonly notes: string;
  readonly lines: readonly InUseLineDraft[];
}

export type InUseErrorKey = 'fa.mvm.dateRequired' | 'fa.mvm.linesRequired' | 'fa.inuse.itemRequired' | 'fa.inuse.quantityInvalid' | 'fa.inuse.valueInvalid';

const decimalPattern = /^\d+([.,]\d{1,6})?$/;
const positive = (value: string) => decimalPattern.test(value.trim()) && Number(value.trim().replace(',', '.')) > 0;
const nonNegative = (value: string) => decimalPattern.test(value.trim());

/** Erorile ciornei înainte de salvare; liniile fără primitor sunt permise în ciornă (lista „De dat în folosință”), validarea le refuză. */
export function inUseErrors(draft: InUseDraft): InUseErrorKey[] {
  const errors: InUseErrorKey[] = [];
  if (draft.date === '') errors.push('fa.mvm.dateRequired');
  if (draft.lines.length === 0) errors.push('fa.mvm.linesRequired');
  if (draft.lines.some((l) => l.itemId === null)) errors.push('fa.inuse.itemRequired');
  if (draft.lines.some((l) => !positive(l.quantity))) errors.push('fa.inuse.quantityInvalid');
  if (draft.lines.some((l) => !nonNegative(l.unitValue))) errors.push('fa.inuse.valueInvalid');
  return errors;
}

/** Liniile fără persoană și fără locație: validarea documentului le refuză (65751). */
export const pendingLines = (lines: readonly { readonly employeeId: number | null; readonly locationId: number | null }[]) =>
  lines.filter((l) => l.employeeId === null && l.locationId === null).length;

/** Împarte o linie a bonului în două: prima păstrează o bucată, a doua restul (numai cantități întregi mai mari decât 1). */
export function splitLine(lines: readonly InUseLineDraft[], lineNumber: number): InUseLineDraft[] {
  const index = lines.findIndex((l) => l.lineNumber === lineNumber);
  const line = lines[index];
  const quantity = Number(line?.quantity.replace(',', '.'));
  if (line === undefined || !Number.isInteger(quantity) || quantity < 2) {
    return [...lines];
  }
  const next = Math.max(...lines.map((l) => l.lineNumber)) + 1;
  const copy = [...lines];
  copy.splice(index, 1, { ...line, quantity: '1' }, { ...line, lineNumber: next, quantity: String(quantity - 1), employeeId: null, locationId: null });
  return copy;
}

const decimal = (value: string) => Number(value.trim().replace(',', '.'));

export const inUseKeys = {
  all: ['fixed-assets', 'in-use'] as const,
  records: (f: InUseFilters) => ['fixed-assets', 'in-use', 'records', f] as const,
  issues: (status: number | undefined, pending: boolean) => ['fixed-assets', 'in-use', 'issues', status ?? 0, pending] as const,
  issue: (id: number) => ['fixed-assets', 'in-use', 'issue', id] as const,
  items: (search: string) => ['fixed-assets', 'in-use', 'items', search] as const,
};

export function useInUseRecords(filters: InUseFilters) {
  return useQuery({
    queryKey: inUseKeys.records(filters),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/in-use/records', {
          params: {
            query: {
              ...(filters.atDate === '' ? {} : { atDate: filters.atDate }),
              ...(filters.employeeId === null ? {} : { employeeId: filters.employeeId }),
              ...(filters.locationId === null ? {} : { locationId: filters.locationId }),
              ...(filters.search.trim() === '' ? {} : { search: filters.search.trim() }),
              skip: filters.skip,
              take: IN_USE_PAGE_SIZE,
            },
          },
          signal,
        }),
      ),
  });
}

export function useInUseIssues(status: number | undefined, pending: boolean) {
  return useQuery({
    queryKey: inUseKeys.issues(status, pending),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/in-use/issues', {
          params: { query: { ...(status === undefined ? {} : { status }), ...(pending ? { pending: true } : {}) } },
          signal,
        }),
      ),
  });
}

export function useInUseIssue(id: number | undefined) {
  return useQuery({
    queryKey: inUseKeys.issue(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/issues/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useInUseItems(search: string) {
  return useQuery({
    queryKey: inUseKeys.items(search),
    placeholderData: keepPreviousData,
    staleTime: 60_000,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/in-use/items', {
          params: { query: search.trim() === '' ? {} : { search: search.trim() } },
          signal,
        }),
      ),
  });
}

const text = (value: string) => (value.trim() === '' ? null : value.trim());

const lines = (d: InUseDraft) =>
  d.lines.map((l) => ({
    lineNumber: l.lineNumber,
    sourceLineId: l.sourceLineId,
    itemId: l.itemId ?? 0,
    itemVariantId: null,
    quantity: decimalOf(decimal(l.quantity)),
    unitValue: decimalOf(decimal(l.unitValue)),
    employeeId: l.employeeId,
    locationId: l.locationId,
    costCenterId: l.costCenterId,
    notes: null,
    placedOn: l.placedOn ?? null,
  }));

/** Seria trimisă serverului (plan 5.1, E9): fără spațiile de la capete; textul gol înseamnă fără serie. */
export const serialNumberOf = (value: string): string | null => (value.trim() === '' ? null : value.trim());

export const inUseApi = {
  /** Seria pozitiei (plan 5.1, E9); textul gol o șterge. */
  setSerialNumber: async (id: number, serialNumber: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/records/{id}/serial-number', {
        params: { path: { id } },
        body: { id, serialNumber: serialNumberOf(serialNumber) },
      }),
    ),
  create: async (transactionTypeId: number, d: InUseDraft) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/issues', {
        body: { transactionTypeId, documentDate: d.date, notes: text(d.notes), lines: lines(d) },
      }),
    ),
  save: async (id: number, d: InUseDraft, rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/in-use/issues/{id}', {
        params: { path: { id } },
        body: { id, documentDate: d.date, notes: text(d.notes), lines: lines(d), rowVersion },
      }),
    ),
  /** openingMismatchReason: motivul confirmat cand preluarea inițială nu se potrivește cu soldul 8035 (65790, pasul M6.4). */
  validate: async (id: number, rowVersion: string, openingMismatchReason?: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/issues/{id}/validate', {
        params: { path: { id } },
        body: { id, rowVersion, openingMismatchReason: openingMismatchReason ?? null },
      }),
    ),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/issues/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  /** Importul CSV al preluării inițiale într-o ciornă OBF-INI (pasul M6.4); cu erori nu se creează nimic. */
  importOpening: async (transactionTypeId: number, date: string, file: File) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/opening-import', {
        body: { transactionTypeId, openingDate: date, fileName: file.name, content: await fileToBase64(file) },
      }),
    ),
};

/** Codul erorii de nepotrivire a preluării inițiale cu soldul 8035 (65790). */
export const OPENING_MISMATCH = 'FA_INUSE_OPENING_MISMATCH';

/** Antetul fișierului de preluare inițială (exemplul din ecran). */
export const OPENING_CSV_HEADER = 'CodArticol;Marca;Locatie;CentruCost;Cantitate;ValoareUnitara;Nota';

export type InUseOpeningCheck = S['InUseOpeningCheckDto'];

/** Evidența în folosință (cu ciorna dată) față de soldul 8035 la data documentului. */
export function useInUseOpeningCheck(date: string, issueId: number | undefined, enabled: boolean) {
  return useQuery({
    queryKey: [...inUseKeys.all, 'opening-check', date, issueId ?? 0] as const,
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/in-use/opening-check', {
          params: { query: issueId === undefined ? { date } : { date, issueId } },
          signal,
        }),
      ),
  });
}

// Mișcările și ieșirile din folosință (02.15 M6 3.2, 3.3; pasul M6.3): transferul, restituirea, casarea și lipsa.
export type InUseOperation = S['InUseOperationDto'];
export type InUseOperationLine = S['InUseOperationLineDto'];
export type InUseOperationListItem = S['InUseOperationListItemDto'];

export const IN_USE_OPERATION_TYPES = ['FixedAssets.InUseTransfer', 'FixedAssets.InUseReturn', 'FixedAssets.InUseWriteOff'] as const;
export const IN_USE_KIND_BY_BEHAVIOR: Readonly<Record<string, number>> = {
  'InUse.Transfer': 1,
  'InUse.Return': 2,
  'InUse.WriteOff': 3,
  'InUse.Shortage': 4,
};
export const IN_USE_KIND_PERMISSION: Readonly<Record<number, string>> = {
  1: 'FixedAssets.InUse.Transfer',
  2: 'FixedAssets.InUse.Return',
  3: 'FixedAssets.InUse.WriteOff',
  4: 'FixedAssets.InUse.WriteOff',
};

export interface InUseOperationLineDraft {
  readonly lineNumber: number;
  readonly recordId: number;
  readonly label: string;
  readonly available: string;
  readonly quantity: string;
  readonly toEmployeeId: number | null;
  readonly toLocationId: number | null;
  /** Locația poziției (sursa), pentru avertismentul inventarului în curs și la liniile încă nesalvate. */
  readonly fromLocationId?: number | null;
  readonly toCostCenterId: number | null;
  readonly condition: number | null;
  readonly treatment: number | null;
  readonly chargeEmployeeId: number | null;
  readonly chargePartner: { readonly id: number; readonly name: string } | null;
  readonly chargeAmount: string;
  readonly dueDate: string;
  readonly decisionRef: string;
}

export interface InUseOperationDraft {
  readonly transactionTypeId: number | null;
  readonly kind: number;
  readonly date: string;
  readonly reason: string;
  readonly notes: string;
  readonly lines: readonly InUseOperationLineDraft[];
  readonly members: readonly { readonly employeeId: number; readonly isChairman: boolean }[];
  /** Casarea (felul 3): gestiunea și materialele recuperate, intrate cu NIR-REC la validare (M6.3; plan 5.1, E16). */
  readonly warehouseId?: number | null;
  readonly recoveries?: readonly RecoveryDraft[];
}

export type InUseOperationErrorKey =
  | RecoveryErrorKey
  | 'fa.mvm.dateRequired'
  | 'fa.mvm.linesRequired'
  | 'fa.inuse.quantityInvalid'
  | 'fa.inuse.op.quantityExceeds'
  | 'fa.inuse.op.receiverRequired'
  | 'fa.inuse.op.locationRequired'
  | 'fa.inuse.op.treatmentRequired'
  | 'fa.inuse.op.chargeRequired'
  | 'fa.inuse.op.committeeRequired'
  | 'fa.inuse.op.transactionRequired';

/**
 * Erorile documentului înainte de salvare, după fel: transferul cere primitorul (65751), restituirea locația, lipsa tratamentul (cea imputată
 * persoana și suma), casarea comisia (65770). Cantitatea nu depășește cantitatea poziției (65754); serverul rămâne autoritatea.
 */
export function inUseOperationErrors(draft: InUseOperationDraft): InUseOperationErrorKey[] {
  const errors: InUseOperationErrorKey[] = [];
  if (draft.transactionTypeId === null) errors.push('fa.inuse.op.transactionRequired');
  if (draft.date === '') errors.push('fa.mvm.dateRequired');
  if (draft.lines.length === 0) errors.push('fa.mvm.linesRequired');
  if (draft.lines.some((l) => !positive(l.quantity))) errors.push('fa.inuse.quantityInvalid');
  else if (draft.lines.some((l) => decimal(l.quantity) > decimal(l.available))) errors.push('fa.inuse.op.quantityExceeds');
  if (draft.kind === 1 && draft.lines.some((l) => l.toEmployeeId === null && l.toLocationId === null)) errors.push('fa.inuse.op.receiverRequired');
  if (draft.kind === 2 && draft.lines.some((l) => l.toLocationId === null)) errors.push('fa.inuse.op.locationRequired');
  if (draft.kind === 4 && draft.lines.some((l) => l.treatment === null)) errors.push('fa.inuse.op.treatmentRequired');
  if (
    draft.kind === 4 &&
    draft.lines.some((l) => l.treatment === 1 && ((l.chargeEmployeeId === null && l.chargePartner === null) || !positive(l.chargeAmount)))
  ) {
    errors.push('fa.inuse.op.chargeRequired');
  }
  if (draft.kind === 3 && draft.members.length === 0) errors.push('fa.inuse.op.committeeRequired');
  if (draft.kind === 3) errors.push(...recoveryErrors({ warehouseId: draft.warehouseId ?? null, recoveries: draft.recoveries ?? [] }));
  return errors;
}

export const inUseOperationKeys = {
  all: ['fixed-assets', 'in-use', 'operations'] as const,
  list: (kind: number | undefined) => ['fixed-assets', 'in-use', 'operations', 'list', kind ?? 0] as const,
  one: (id: number) => ['fixed-assets', 'in-use', 'operations', 'one', id] as const,
};

export function useInUseOperations(kind: number | undefined) {
  return useQuery({
    queryKey: inUseOperationKeys.list(kind),
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/fixed-assets/in-use/operations', {
          params: { query: kind === undefined ? {} : { kind } },
          signal,
        }),
      ),
  });
}

export function useInUseOperation(id: number | undefined) {
  return useQuery({
    queryKey: inUseOperationKeys.one(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/operations/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Liniile trimise la server; centrul de cost: al primitorului la transfer, al venitului din imputare (7581) la lipsa imputata. */
export const operationLines = (d: InUseOperationDraft) =>
  d.lines.map((l) => ({
    lineNumber: l.lineNumber,
    inUseRecordId: l.recordId,
    quantity: decimalOf(decimal(l.quantity)),
    toEmployeeId: d.kind === 1 ? l.toEmployeeId : null,
    toLocationId: d.kind <= 2 ? l.toLocationId : null,
    toCostCenterId: d.kind === 1 || (d.kind === 4 && l.treatment === 1) ? l.toCostCenterId : null,
    condition: d.kind === 2 ? l.condition : null,
    treatment: d.kind === 4 ? l.treatment : null,
    chargeEmployeeId: d.kind === 4 && l.treatment === 1 ? l.chargeEmployeeId : null,
    chargePartnerId: d.kind === 4 && l.treatment === 1 && l.chargeEmployeeId === null ? (l.chargePartner?.id ?? null) : null,
    chargeAmount: d.kind === 4 && l.treatment === 1 && positive(l.chargeAmount) ? decimalOf(decimal(l.chargeAmount)) : null,
    dueDate: d.kind === 4 && l.treatment === 1 && l.dueDate !== '' ? l.dueDate : null,
    decisionRef: d.kind === 4 && l.treatment === 1 ? text(l.decisionRef) : null,
    notes: null,
  }));

/** Materialele recuperate numai la casare; la celelalte feluri nimic. */
export const operationRecoveries = (d: InUseOperationDraft) =>
  d.kind === 3 ? recoveryBody({ warehouseId: d.warehouseId ?? null, recoveries: d.recoveries ?? [] }) : { recoveryWarehouseId: null, recoveries: [] };

const operationMembers = (d: InUseOperationDraft) =>
  d.kind === 3 ? d.members.map((m) => ({ employeeId: m.employeeId, isChairman: m.isChairman, role: null })) : [];

export const inUseOperationApi = {
  create: async (d: InUseOperationDraft) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/operations', {
        body: {
          transactionTypeId: d.transactionTypeId ?? 0,
          documentDate: d.date,
          reason: text(d.reason),
          notes: text(d.notes),
          lines: operationLines(d),
          members: operationMembers(d),
          ...operationRecoveries(d),
        },
      }),
    ),
  save: async (id: number, d: InUseOperationDraft, rowVersion: string) =>
    unwrap(
      await api.PUT('/api/fixed-assets/in-use/operations/{id}', {
        params: { path: { id } },
        body: {
          id,
          documentDate: d.date,
          reason: text(d.reason),
          notes: text(d.notes),
          lines: operationLines(d),
          members: operationMembers(d),
          rowVersion,
          ...operationRecoveries(d),
        },
      }),
    ),
  validate: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/operations/{id}/validate', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  cancel: async (id: number, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/operations/{id}/cancel', {
        params: { path: { id } },
        body: { id, rowVersion },
      }),
    ),
  reverse: async (id: number, reason: string, rowVersion: string) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/operations/{id}/reverse', {
        params: { path: { id } },
        body: { id, reversalDate: null, reason, rowVersion },
      }),
    ),
};

export const inUseOperationPdfUrl = (id: number) => `/api/fixed-assets/in-use/operations/${id}/print`;

// Fișa pe persoană sau locație și „Bunurile mele” (pasul M6.5, m6-03).
export type InUseSheet = S['InUseSheetDto'];
export type InUseSheetPosition = S['InUseSheetPositionDto'];

export interface InUseSheetFilters {
  readonly mode: 'person' | 'location';
  readonly employeeId: number | null;
  readonly locationId: number | null;
  readonly date: string;
  readonly from: string;
  readonly includeAssets: boolean;
  readonly includeThirdParty: boolean;
  readonly showValues: boolean;
}

/** Parametrii fișei; undefined până se alege persoana sau locația (serverul o cere). */
export function sheetQuery(f: InUseSheetFilters): Record<string, string | number | boolean> | undefined {
  const target = f.mode === 'person' ? f.employeeId : f.locationId;
  if (target === null) return undefined;
  return {
    ...(f.mode === 'person' ? { employeeId: target } : { locationId: target }),
    ...(f.date === '' ? {} : { date: f.date }),
    ...(f.from === '' ? {} : { from: f.from }),
    includeAssets: f.mode === 'person' && f.includeAssets,
    includeThirdParty: f.includeThirdParty,
    showValues: f.showValues,
  };
}

/** Pozițiile încă neconfirmate de persoană. */
export const unconfirmedIds = (positions: readonly { readonly id: number; readonly lastConfirmedOn: string | null }[]) =>
  positions.filter((p) => p.lastConfirmedOn === null).map((p) => p.id);

export const inUseSheetKeys = {
  sheet: (q: Record<string, string | number | boolean> | undefined) => ['fixed-assets', 'in-use', 'sheet', q ?? null] as const,
  mine: ['fixed-assets', 'in-use', 'mine'] as const,
};

export function useInUseSheet(filters: InUseSheetFilters) {
  const query = sheetQuery(filters);
  return useQuery({
    queryKey: inUseSheetKeys.sheet(query),
    enabled: query !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/sheet', { params: { query: query ?? {} }, signal })),
  });
}

/** Persoanele care nu au confirmat primirea în anul curent (lista rândului „De făcut” din tabloul de bord). */
export function useUnconfirmedReceipts() {
  return useQuery({
    queryKey: [...inUseSheetKeys.mine, 'unconfirmed'] as const,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/unconfirmed', { signal })),
  });
}

export function useMyInUseItems() {
  return useQuery({
    queryKey: inUseSheetKeys.mine,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/in-use/mine', { signal })),
  });
}

export const inUseSheetApi = {
  /** Confirmă primirea pozițiilor date (toate cele proprii, fără listă); o confirmare pe poziție și an. */
  confirm: async (recordIds: readonly number[] | null) =>
    unwrap(
      await api.POST('/api/fixed-assets/in-use/mine/confirm', {
        body: { recordIds: recordIds === null ? null : [...recordIds] },
      }),
    ),
  print: (query: Record<string, string | number | boolean>) => downloadFile('/api/fixed-assets/in-use/sheet/print', query, 'fisa-obiecte-inventar.pdf'),
};
