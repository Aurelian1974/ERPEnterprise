import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { SavedOption } from '../components/savedOption';
import type { TextKey } from '../i18n';
import { decimalForApi, isQuantity, optionalDecimalForApi, typedDecimal } from '../format/typedNumber';

type Schemas = components['schemas'];
export type StockDocument = Schemas['StockDocumentDto'];
export type StockDocumentItem = Schemas['StockDocumentItemDto'];
export type StockDocumentLine = Schemas['StockDocumentLineDto'];
export type SaveStockDocument = Schemas['SaveStockDocument'];
export type MovementReason = Schemas['MovementReasonDto'];
export type TransitShipment = Schemas['TransitShipmentDto'];
export type StockMovement = Schemas['StockMovementDto'];
export type VariantOption = Schemas['StockVariantOptionDto'];

/** Un tip de document de stoc (02.05, S2 3.3): de unde iese si unde intra marfa, ce cere antetul si linia. */
export interface DocumentTypeInfo {
  readonly code: string;
  /** Grupa drepturilor de editare si de validare (`Inv.<grupa>.Edit`, `Inv.<grupa>.Validate`), ca `StockDocumentTypes` de pe server. */
  readonly rights: 'Transfer' | 'LoadUnload' | 'Consumption' | 'ProductionNote' | 'Custody';
  readonly label: TextKey;
  readonly from: boolean;
  readonly to: boolean;
  readonly reason?: 1 | -1;
  readonly costCenter?: boolean;
  readonly unitCost?: 'required' | 'optional';
  readonly custody?: boolean;
  /** Bonul de consum: obiectele de inventar au persoana sau locatia primitoare (02.15 M6.2), pentru darea in folosinta. */
  readonly receivers?: boolean;
  /** Intrarea din recuperari (RC): creata de Mijloace fixe; in Stocuri numai validarea ciornei in asteptare (decizia D2), fara document nou. */
  readonly systemOnly?: boolean;
}

export const documentTypes: Readonly<Record<string, DocumentTypeInfo>> = {
  NP: { code: 'NP', rights: 'Transfer', label: 'inv.doc.NP', from: true, to: true },
  NR: { code: 'NR', rights: 'Transfer', label: 'inv.doc.NR', from: true, to: true },
  NI: { code: 'NI', rights: 'LoadUnload', label: 'inv.doc.NI', from: false, to: true, reason: 1, unitCost: 'optional' },
  ND: { code: 'ND', rights: 'LoadUnload', label: 'inv.doc.ND', from: true, to: false, reason: -1 },
  BC: { code: 'BC', rights: 'Consumption', label: 'inv.doc.BC', from: true, to: false, costCenter: true, receivers: true },
  PF: { code: 'PF', rights: 'ProductionNote', label: 'inv.doc.PF', from: false, to: true, unitCost: 'required' },
  CI: { code: 'CI', rights: 'Custody', label: 'inv.doc.CI', from: false, to: true, unitCost: 'required', custody: true },
  CE: { code: 'CE', rights: 'Custody', label: 'inv.doc.CE', from: true, to: false, custody: true },
  RC: { code: 'RC', rights: 'LoadUnload', label: 'inv.doc.RC', from: false, to: true, unitCost: 'required', systemOnly: true },
};

export const DocumentStatus = { Draft: 1, Validated: 2, Reversed: 3, Cancelled: 4 } as const;
export const ApprovalStatus = { None: 0, Pending: 1, Approved: 2, Rejected: 3 } as const;

export const statusLabel = (status: number): TextKey =>
  (({ 1: 'inv.status.draft', 2: 'inv.status.validated', 3: 'inv.status.reversed', 4: 'inv.status.cancelled' }) as Record<number, TextKey>)[status] ??
  'inv.status.draft';

export const approvalLabel = (status: number): TextKey | undefined =>
  (({ 1: 'inv.approval.pending', 2: 'inv.approval.approved', 3: 'inv.approval.rejected' }) as Record<number, TextKey>)[status];

export const shipmentStatusLabel = (status: number): TextKey =>
  (
    ({ 1: 'inv.shipment.sent', 2: 'inv.shipment.partial', 3: 'inv.shipment.received', 4: 'inv.shipment.differences', 5: 'inv.shipment.closed' }) as Record<
      number,
      TextKey
    >
  )[status] ?? 'inv.shipment.sent';

/** Rezolvarile unei diferente la primire (S2 3.4): lipsa (1–4) sau plus (5). */
export const resolutions: readonly { readonly value: number; readonly label: TextKey; readonly forShortage: boolean }[] = [
  { value: 1, label: 'inv.resolution.stay', forShortage: true },
  { value: 2, label: 'inv.resolution.return', forShortage: true },
  { value: 3, label: 'inv.resolution.charged', forShortage: true },
  { value: 4, label: 'inv.resolution.transit', forShortage: true },
  { value: 5, label: 'inv.resolution.surplus', forShortage: false },
];

/** Diferenta unei linii primite (text invariant): pozitiva = lipsa, negativa = plus, zero = fara diferenta. Fara calcule cu number pe bani. */
export function receiptDifference(sent: string, received: string): 'none' | 'shortage' | 'surplus' | 'invalid' {
  const typed = typedDecimal(received);
  if (typed === undefined || !isQuantity(received)) {
    return 'invalid';
  }
  const scale = (value: string) => {
    const [whole, fraction = ''] = value.split('.');
    return BigInt(`${whole}${fraction.padEnd(6, '0')}`);
  };
  const delta = scale(sent) - scale(typed);
  return delta === 0n ? 'none' : delta > 0n ? 'shortage' : 'surplus';
}

/** Liniile din editor -> corpul cererii (cantitati si costuri ca text invariant). */
export interface EditorLine {
  readonly itemVariantId: number;
  readonly label: string;
  readonly qty: string;
  readonly unitCost: string;
  /** Lotul si termenul (BBD) de pe ambalaj, la intrari; termenul e data ISO sau gol. */
  readonly lotCode: string;
  readonly expiry: string;
  readonly confirmNewExpiry: boolean;
  /** Primitorul obiectului de inventar pe bonul de consum (02.15 M6.2); serverul il pastreaza numai pe articolele de tip obiect de inventar. */
  readonly employee?: { readonly id: number; readonly name: string } | null;
  readonly locationId?: string;
  /** Locatia salvata: se vede si cand lista locatiilor nu o are (dezactivata intre timp) sau nu se cere (fara dreptul de editare). */
  readonly savedLocation?: SavedOption | null;
  /** Linia salvata e obiect de inventar (true/false); necunoscut (undefined) pana la salvare. */
  readonly inventoryObject?: boolean;
}

/**
 * Inca un primitor pentru acelasi obiect de inventar (M6.2): o linie noua, imediat dupa cea data, cu acelasi articol, cantitatea de completat si
 * fara primitor; cantitatile se impart de utilizator (darea automata pastreaza fiecare linie cu primitorul ei).
 */
export function splitLine(lines: readonly EditorLine[], index: number): EditorLine[] {
  const source = lines[index];
  if (source === undefined) {
    return [...lines];
  }
  const copy: EditorLine = { ...source, qty: '', employee: null, locationId: source.locationId ?? '' };
  return [...lines.slice(0, index + 1), copy, ...lines.slice(index + 1)];
}

export function toLinesBody(lines: readonly EditorLine[]): SaveStockDocument['lines'] {
  return lines.map((l) => ({
    itemVariantId: l.itemVariantId,
    uomId: null,
    qty: decimalForApi(l.qty),
    uomFactor: '1',
    unitCost: optionalDecimalForApi(l.unitCost),
    fromDepotId: null,
    fromWarehouseId: null,
    toDepotId: null,
    toWarehouseId: null,
    costCenterId: null,
    projectId: null,
    lotCode: l.lotCode.trim() === '' ? null : l.lotCode.trim(),
    expiryDate: l.expiry === '' ? null : l.expiry,
    confirmNewExpiry: l.confirmNewExpiry,
    employeeId: l.employee?.id ?? null,
    locationId: l.locationId === undefined || l.locationId === '' ? null : Number(l.locationId),
  }));
}

export const documentKeys = {
  all: ['inventory', 'documents'] as const,
  list: (types: string, status: number | undefined) => ['inventory', 'documents', 'list', types, status ?? 0] as const,
  detail: (id: number) => ['inventory', 'documents', 'detail', id] as const,
  shipments: ['inventory', 'transit-shipments'] as const,
  destinations: ['inventory', 'transfer-destinations'] as const,
};

export function useStockDocuments(types: readonly string[], status: number | undefined) {
  return useQuery({
    queryKey: documentKeys.list(types.join(','), status),
    queryFn: async ({ signal }) => {
      const pages = await Promise.all(
        types.map(async (type) =>
          unwrap(
            await api.GET('/api/inventory/documents', {
              params: { query: { DocumentType: type, ...(status === undefined ? {} : { Status: status }) } },
              signal,
            }),
          ),
        ),
      );
      return pages.flat().sort((a, b) => (a.documentDate === b.documentDate ? b.id - a.id : a.documentDate < b.documentDate ? 1 : -1));
    },
    placeholderData: keepPreviousData,
  });
}

export function useStockDocument(id: number | undefined) {
  return useQuery({
    queryKey: documentKeys.detail(id ?? 0),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/documents/{id}', { params: { path: { id: id ?? 0 } }, signal })),
    enabled: id !== undefined,
  });
}

export function useMovementReasons() {
  return useQuery({
    queryKey: ['inventory', 'movement-reasons'] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/movement-reasons', { signal })),
    staleTime: 5 * 60_000,
  });
}

/** Locatiile primitoare ale bonului de consum, prin Stocuri (dreptul bonului, fara drepturile Nucleului; 02.15 M6.2). */
export function useReceiverLocations(enabled: boolean) {
  return useQuery({
    queryKey: ['inventory', 'receivers'] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/receivers', { signal })).locations,
    staleTime: 5 * 60_000,
    enabled,
  });
}

/** Gestiunile spre care se poate preda: toate cele active ale firmei, nu numai cele pe care are drept cine preda (02.05, S1 3.7). */
export function useTransferDestinations(enabled: boolean) {
  return useQuery({
    queryKey: documentKeys.destinations,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/transfer-destinations', { signal })),
    enabled,
  });
}

/** Primitorii bonului de consum cautati dupa nume sau marca (angajatii activi ai firmei curente). */
export async function searchReceivers(search: string): Promise<{ id: number; name: string }[]> {
  const choices = unwrap(await api.GET('/api/inventory/receivers', { params: { query: { search } } }));
  return choices.employees.map((e) => ({ id: e.id, name: e.name }));
}

export function useTransitShipments(openOnly: boolean) {
  return useQuery({
    queryKey: [...documentKeys.shipments, openOnly] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/transit-shipments', { params: { query: { OpenOnly: openOnly } }, signal })),
  });
}

export function useStockMovements(warehouseId: number | undefined, itemVariantId: number | undefined, afterSeq: number | undefined) {
  return useQuery({
    queryKey: ['inventory', 'movements', warehouseId ?? 0, itemVariantId ?? 0, afterSeq ?? 0] as const,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/inventory/movements', {
          params: {
            query: {
              ...(warehouseId === undefined ? {} : { WarehouseId: warehouseId }),
              ...(itemVariantId === undefined ? {} : { ItemVariantId: itemVariantId }),
              ...(afterSeq === undefined ? {} : { AfterSeq: afterSeq }),
              Top: 200,
            },
          },
          signal,
        }),
      ),
    placeholderData: keepPreviousData,
  });
}

export async function searchVariants(search: string, warehouseId: number | undefined): Promise<VariantOption[]> {
  return unwrap(
    await api.GET('/api/inventory/variants', {
      params: { query: { ...(search.trim() === '' ? {} : { Search: search.trim() }), ...(warehouseId === undefined ? {} : { WarehouseId: warehouseId }) } },
    }),
  );
}

export const documentsApi = {
  async save(body: SaveStockDocument) {
    return body.id == null
      ? unwrap(await api.POST('/api/inventory/documents', { body }))
      : unwrap(await api.PUT('/api/inventory/documents/{id}', { params: { path: { id: body.id } }, body }));
  },
  async validate(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/documents/{id}/validate', { params: { path: { id } }, body: { rowVersion } }));
  },
  async reverse(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/documents/{id}/reverse', { params: { path: { id } }, body: { id, documentDate: null, rowVersion } }));
  },
  async cancel(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/documents/{id}/cancel', { params: { path: { id } }, body: { rowVersion } }));
  },
  async approve(id: number, approve: boolean, note: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/documents/{id}/approve', { params: { path: { id } }, body: { id, approve, note, rowVersion } }));
  },
  async createReceipt(shipmentId: number, documentDate: string) {
    return unwrap(
      await api.POST('/api/inventory/transit-shipments/{id}/receipt', { params: { path: { id: shipmentId } }, body: { shipmentId, documentDate } }),
    );
  },
  async saveReceipt(id: number, lines: { lineId: number; receivedQtyBase: string; resolution: number | null }[], rowVersion: string) {
    return unwrap(await api.PUT('/api/inventory/documents/{id}/receipt', { params: { path: { id } }, body: { id, notes: null, lines, rowVersion } }));
  },
};
