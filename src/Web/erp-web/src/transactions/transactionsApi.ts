import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { compareDecimals, decimalOf, positiveDecimal, subtractDecimals } from '../format/money';
import { usePreview } from '../components/usePreview';

export type TransactionsPage = components['schemas']['TransactionsPageDto'];
export type TransactionAdmin = components['schemas']['TransactionAdminDto'];
export type TransactionBehavior = components['schemas']['TransactionBehaviorDto'];
export type TransactionRole = components['schemas']['TransactionRoleDto'];
export type TransactionSourceAdmin = components['schemas']['TransactionSourceAdminDto'];
export type SaveTransaction = components['schemas']['SaveTransactionType'];
export type TransactionType = components['schemas']['TransactionTypeDto'];
export type SourceDocument = components['schemas']['SourceDocumentRow'];
export type GenerationLine = components['schemas']['GenerationLineDto'];

export const transactionKeys = { all: ['core', 'transaction-types'] as const };

/** Configurare › Documente › Tranzactii (02.01, 3.6; a1-01). */
export function useTransactionTypes() {
  return useQuery({
    queryKey: transactionKeys.all,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/transaction-types', { signal })),
  });
}

export const transactionApi = {
  async save(body: SaveTransaction) {
    return body.id === null
      ? unwrap(await api.POST('/api/core/transaction-types', { body }))
      : unwrap(await api.PUT('/api/core/transaction-types/{id}', { params: { path: { id: body.id } }, body }));
  },
  async forDocument(documentType: string, signal: AbortSignal) {
    return unwrap(await api.GET('/api/core/document-generation/transactions', { params: { query: { DocumentType: documentType } }, signal }));
  },
  async get(id: number, signal: AbortSignal) {
    return unwrap(await api.GET('/api/core/document-generation/transactions/{id}', { params: { path: { id } }, signal }));
  },
  async sources(
    query: { transactionTypeId: number; sourceDocumentType: string; partnerId?: number; warehouseId?: number; currencyCode?: string },
    signal: AbortSignal,
  ) {
    return unwrap(
      await api.GET('/api/core/document-generation/sources', {
        params: {
          query: {
            TransactionTypeId: query.transactionTypeId,
            SourceDocumentType: query.sourceDocumentType,
            ...(query.partnerId === undefined ? {} : { PartnerId: query.partnerId }),
            ...(query.warehouseId === undefined ? {} : { WarehouseId: query.warehouseId }),
            ...(query.currencyCode === undefined ? {} : { CurrencyCode: query.currencyCode }),
          },
        },
        signal,
      }),
    );
  },
  async lines(transactionTypeId: number, sourceDocumentType: string, documentIds: number[], signal: AbortSignal) {
    return unwrap(await api.POST('/api/core/document-generation/lines', { body: { transactionTypeId, sourceDocumentType, documentIds }, signal }));
  },
};

/** Starea formularului unei tranzactii (a1-01), inainte de trimitere. */
export interface TransactionDraft {
  readonly id: number | null;
  readonly copiedFromId: number | null;
  readonly companyId: number | null;
  readonly documentType: string;
  readonly behavior: string;
  readonly code: string;
  readonly name: string;
  readonly overTolerancePct: number;
  readonly allowManualLines: boolean;
  readonly allowCostCenter: boolean;
  readonly postingFlags: string;
  readonly defaultsJson: string;
  readonly description: string;
  readonly isActive: boolean;
  readonly sortOrder: number;
  readonly sources: readonly { sourceDocumentType: string; allowedStatuses: readonly number[]; filterCode: string }[];
  readonly roles: readonly TransactionRole[];
  readonly rowVersion: string | null;
}

// Ordine fixa, ca un rol sau o sursa schimbata si adusa inapoi sa nu ramana modificare nesalvata (UI-18).
const byRole = (roles: readonly TransactionRole[]): TransactionRole[] => [...roles].sort((a, b) => a.roleId - b.roleId);
export const bySource = (sources: TransactionDraft['sources']): TransactionDraft['sources'] =>
  [...sources].sort((a, b) => (a.sourceDocumentType < b.sourceDocumentType ? -1 : 1));

export function draftOf(t: TransactionAdmin): TransactionDraft {
  return {
    id: t.id,
    copiedFromId: null,
    companyId: t.companyId,
    documentType: t.documentType,
    behavior: t.behavior,
    code: t.code,
    name: t.name,
    overTolerancePct: Number(t.overTolerancePct),
    allowManualLines: t.allowManualLines,
    allowCostCenter: t.allowCostCenter,
    postingFlags: t.postingFlags.join(', '),
    defaultsJson: t.defaultsJson ?? '',
    description: t.description ?? '',
    isActive: t.isActive,
    sortOrder: t.sortOrder,
    sources: bySource(
      t.sources.map((s) => ({
        sourceDocumentType: s.sourceDocumentType,
        allowedStatuses: [...s.allowedStatuses].sort((a, b) => a - b),
        filterCode: s.filterCode ?? '',
      })),
    ),
    roles: byRole(t.roles),
    rowVersion: t.rowVersion,
  };
}

/** „Copiaza”: aceeasi tranzactie, fara cod, cu denumirea de completat; drepturile si implicitele nu se mostenesc (o implicita ar fi dubla, 50048). */
export function copyOf(t: TransactionAdmin): TransactionDraft {
  const draft = draftOf(t);
  return {
    ...draft,
    id: null,
    copiedFromId: t.id,
    code: '',
    name: `${t.name} (copie)`,
    isActive: true,
    rowVersion: null,
    roles: draft.roles.map((r) => ({ roleId: r.roleId, isDefault: false })),
  };
}

export const splitFlags = (text: string): string[] =>
  text
    .split(/[,;\s]+/)
    .map((f) => f.trim())
    .filter((f) => f !== '');

export function toSaveBody(d: TransactionDraft): SaveTransaction {
  return {
    id: d.id,
    copiedFromId: d.copiedFromId,
    companyId: d.companyId,
    documentType: d.documentType,
    behavior: d.behavior,
    code: d.code.trim(),
    name: d.name.trim(),
    overTolerancePct: decimalOf(d.overTolerancePct),
    allowManualLines: d.allowManualLines,
    allowCostCenter: d.allowCostCenter,
    postingFlags: splitFlags(d.postingFlags),
    defaultsJson: d.defaultsJson.trim() === '' ? null : d.defaultsJson.trim(),
    description: d.description.trim() === '' ? null : d.description.trim(),
    isActive: d.isActive,
    sortOrder: d.sortOrder,
    sources: d.sources.map((s) => ({
      sourceDocumentType: s.sourceDocumentType,
      allowedStatuses: [...s.allowedStatuses],
      filterCode: s.filterCode === '' ? null : s.filterCode,
    })),
    roles: [...d.roles],
    rowVersion: d.rowVersion,
  };
}

/** Schimbarea comportamentului (doar pe o tranzactie proprie nefolosita): sursele se iau din nou din comportament. */
export function withBehavior(d: TransactionDraft, behavior: string): TransactionDraft {
  return { ...d, behavior, sources: [] };
}

/** Unul din roluri poate fi implicit; bifarea implicitei pe un rol il adauga si la „pot folosi”. */
export function setRole(
  roles: readonly TransactionRole[],
  roleId: number,
  change: { allowed?: boolean | undefined; isDefault?: boolean | undefined },
): TransactionRole[] {
  const others = roles.filter((r) => r.roleId !== roleId);
  const current = roles.find((r) => r.roleId === roleId);
  const allowed = change.allowed ?? (current !== undefined || change.isDefault === true);
  if (!allowed) {
    return others;
  }
  return byRole([...others, { roleId, isDefault: change.isDefault ?? current?.isDefault ?? false }]);
}

/** Starile permise ale sursei, dupa o bifare: nu se poate ramane fara nicio stare (gol ar insemna „toate”). */
export function toggleStatus(current: readonly number[], status: number, on: boolean): number[] {
  const next = on ? [...new Set([...current, status])] : current.filter((s) => s !== status);
  return next.sort((a, b) => a - b);
}

// ---- Asistentul de generare (3.6.4) ----

/** Cum se vede un rand la pasul 3: cat se preia peste disponibil (text zecimal, exact) si daca incape in maximul preluabil. */
export interface PickStatus {
  readonly state: 'ok' | 'tolerance' | 'over' | 'empty';
  readonly excess: string;
}

export function pickStatus(line: GenerationLine, qty: number | null): PickStatus {
  const taken = qty === null ? '0' : decimalOf(qty);
  if (compareDecimals(taken) <= 0) {
    return { state: 'empty', excess: '0' };
  }
  // Cantitatile vin ca text zecimal (NET-25); aici doar se coloreaza randul, limita o verifica serverul la generare.
  const excess = positiveDecimal(subtractDecimals(taken, line.available));
  if (line.maxTakeable !== null && compareDecimals(taken, line.maxTakeable) > 0) {
    return { state: 'over', excess };
  }
  return { state: compareDecimals(excess) > 0 ? 'tolerance' : 'ok', excess };
}

/** Procentul din linie al depasirilor in toleranta, pe cheia randului, calculat de server (UI-05); fara depasiri nu se cere nimic. */
export function useExcessPercents(rows: readonly { readonly key: string; readonly total: string; readonly excess: string }[]) {
  const ready = rows.filter((r) => compareDecimals(r.total) > 0);
  return usePreview(['core', 'generation', 'excess'], ready.length === 0 ? null : ready, async (body, signal) => {
    const lines = body.map(({ total, excess }) => ({ total, excess }));
    const percents = unwrap(await api.POST('/api/core/document-generation/excess-preview', { body: { lines }, signal }));
    return Object.fromEntries(body.map((r, i) => [r.key, percents[i]?.percent ?? null]));
  });
}

export const lineKey = (line: Pick<GenerationLine, 'documentId' | 'lineId'>) => `${line.documentId}/${line.lineId ?? 'antet'}`;

/** Data ca text ISO (aaaa-ll-zz sau cu ora), cum o intoarce API-ul, pentru formatDate. */
export const asDate = (iso: string): Date => new Date(iso.length === 10 ? `${iso}T00:00:00` : iso);
