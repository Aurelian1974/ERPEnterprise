import { sumAmounts } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import type { TextKey } from '../i18n';

type Schemas = components['schemas'];
export type CountItem = Schemas['InventoryCountItemDto'];
export type CountDetail = Schemas['InventoryCountDto'];
export type CountList = Schemas['InventoryListDto'];
export type CountListLine = Schemas['InventoryListLineDto'];
export type CountDifference = Schemas['InventoryDifferenceDto'];
export type Settlement = Schemas['InventorySettlementDto'];
export type SettlementPair = Schemas['SettlementPairDto'];
export type Imputation = Schemas['ImputationDto'];
export type ShrinkageNorm = Schemas['ShrinkageNormDto'];
export type ConfusableGroup = Schemas['ConfusableGroupDto'];
export type InventoryStatusRow = Schemas['InventoryStatusRowDto'];
export type StockAccuracyRow = Schemas['StockAccuracyRowDto'];
export type SaveCount = Schemas['SaveInventoryCount'];
export type InventoryFile = Schemas['InventoryFile'];

/** Tipul inventarului (S6 3.1). */
export const CountType = { Annual: 1, Periodic: 2, Handover: 3, Unannounced: 4, Event: 5 } as const;

/** Blocarea (S6 regula 5): 1 gestiunea, 2 articolele din perimetru, 3 fara blocare. */
export const FreezeMode = { Warehouse: 1, ScopeItems: 2, None: 3 } as const;

/** Starea inventarului: 1 ciorna, 2 in numarare, 3 numarare inchisa, 4 diferente stabilite, 5 finalizat, 6 anulat. */
export const CountStatus = { Draft: 1, Counting: 2, CountingClosed: 3, Settled: 4, Finalized: 5, Cancelled: 6 } as const;

/** Rolul in comisie: 1 presedinte, 2 membru, 3 asista (gestionarul). */
export const CommissionRole = { President: 1, Member: 2, Attends: 3 } as const;

/** Perechea minus ↔ plus: 1 compensare, 2 corectie de lot. */
export const PairKind = { Compensation: 1, LotCorrection: 2 } as const;

export const countTypeLabel = (type: number): TextKey =>
  (
    ({
      1: 'inv.count.type.annual',
      2: 'inv.count.type.periodic',
      3: 'inv.count.type.handover',
      4: 'inv.count.type.unannounced',
      5: 'inv.count.type.event',
    }) as Record<number, TextKey>
  )[type] ?? 'inv.count.type.periodic';

export const freezeModeLabel = (mode: number): TextKey =>
  (({ 1: 'inv.count.freeze.warehouse', 2: 'inv.count.freeze.scope', 3: 'inv.count.freeze.none' }) as Record<number, TextKey>)[mode] ??
  'inv.count.freeze.warehouse';

export const countStatusLabel = (status: number): TextKey =>
  (
    ({
      1: 'inv.count.status.draft',
      2: 'inv.count.status.counting',
      3: 'inv.count.status.countingClosed',
      4: 'inv.count.status.settled',
      5: 'inv.count.status.finalized',
      6: 'inv.count.status.cancelled',
    }) as Record<number, TextKey>
  )[status] ?? 'inv.count.status.draft';

/** Pastila starii: gri ciorna si anulat, galben in lucru, violet stabilit, verde finalizat. */
export const countStatusTone = (status: number): string =>
  (({ 1: 'off', 2: 'warn', 3: 'warn', 4: 'violet', 5: 'ok', 6: 'off' }) as Record<number, string>)[status] ?? 'off';

export const roleLabel = (role: number): TextKey =>
  (({ 1: 'inv.count.role.president', 2: 'inv.count.role.member', 3: 'inv.count.role.attends' }) as Record<number, TextKey>)[role] ?? 'inv.count.role.member';

/** Tipurile care cer decizia de inventariere la pornire (S6 3.1). */
export const needsDecision = (type: number): boolean => type !== CountType.Periodic;

/** Progresul numararii: cheile din evidenta numarate in runda 1, in procente intregi. */
export function countProgress(counted: number, total: number): number {
  return total === 0 ? 0 : Math.floor((counted * 100) / total);
}

/** Comisia e completa la pornire: un presedinte si cel putin un membru (gestionarii doar „asista”, verificat de server, 54659). */
export function commissionComplete(members: readonly { readonly role: number }[]): boolean {
  return members.some((m) => m.role === CommissionRole.President) && members.some((m) => m.role === CommissionRole.Member);
}

/** Starea unei linii a listei (macheta s6-02): renumarare ceruta, zero confirmat, numarata, lot nou sau de cautat. */
export function lineState(line: CountListLine): TextKey {
  if (line.isForeignSerial) return 'inv.count.line.foreignSerial';
  if (line.recountRound != null) return 'inv.count.line.recount';
  if (!line.isCounted) return 'inv.count.line.toFind';
  if (!line.inSnapshot) return 'inv.count.line.found';
  const last = line.round3 ?? line.round2 ?? line.round1;
  return last !== null && last !== undefined && Number(last) === 0 ? 'inv.count.line.zero' : 'inv.count.line.counted';
}

/** Cheia afisata a unei linii: CKU-ul, lotul nou (cod·termen) sau seria; fara lot, codul articolului. */
export function keyLabel(line: Pick<CountListLine, 'variantCode' | 'ckuCode' | 'lotCode' | 'newLotCode' | 'serialNo'>): string {
  if (line.serialNo != null) return line.serialNo;
  if (line.ckuCode != null) return line.ckuCode;
  if (line.lotCode != null) return `${line.variantCode}·${line.lotCode}`;
  if (line.newLotCode != null) return `${line.variantCode}·${line.newLotCode}`;
  return line.variantCode;
}

/** Cauzele stabilite ale unei diferente, ca text scurt (macheta s6-03); fara diferenta sau nestabilita, cheia textului. */
export function settlementParts(d: CountDifference): { key: TextKey; qty: string }[] {
  const parts: { key: TextKey; qty: string }[] = [
    { key: 'inv.count.mode.compensation', qty: d.compensatedQty },
    { key: 'inv.count.mode.lotCorrection', qty: d.lotCorrectionQty },
    { key: 'inv.count.mode.shrinkage', qty: d.shrinkageQty },
    { key: 'inv.count.mode.chargeable', qty: d.chargeableQty },
    { key: 'inv.count.mode.nonChargeable', qty: d.nonChargeableQty },
  ];
  return parts.filter((p) => Number(p.qty) > 0);
}

/** Totalul imputat pe persoane (valoare, TVA si totalul lor), adunat exact. */
export function imputationTotals(rows: readonly Imputation[]): { person: string; amount: string; vat: string; total: string }[] {
  const byPerson = new Map<string, { amount: string; vat: string }>();
  for (const r of rows) {
    const key = r.personName ?? '—';
    const current = byPerson.get(key);
    byPerson.set(key, { amount: sumAmounts([current?.amount, r.amount]), vat: sumAmounts([current?.vat, r.vatAmount]) });
  }
  return [...byPerson.entries()].map(([person, v]) => ({ person, ...v, total: sumAmounts([v.amount, v.vat]) }));
}

/** Verificarile finalizarii (macheta s6-05), din stabilire si din fisa inventarului. */
export function finalizeChecks(count: CountDetail, settlement: Settlement, hasMinutes: boolean): { key: TextKey; ok: boolean }[] {
  const s = settlement.summary;
  return [
    { key: 'inv.count.check.settled', ok: s.unsettledLines === 0 && count.status >= CountStatus.Settled },
    { key: 'inv.count.check.shrinkage', ok: settlement.shrinkage.every((x) => Number(x.shrinkageQty) <= Number(x.admittedQty)) },
    { key: 'inv.count.check.approval', ok: !s.needsApproval || s.approvedAt != null },
    { key: 'inv.count.check.minutes', ok: hasMinutes },
  ];
}

/** Salveaza un fisier venit ca JSON (continutul Base64), de exemplu PDF-ul listei sau al procesului-verbal. */
export function saveInventoryFile(file: InventoryFile): void {
  const bytes = Uint8Array.from(atob(file.content), (c) => c.charCodeAt(0));
  const url = URL.createObjectURL(new Blob([bytes], { type: file.contentType }));
  const link = document.createElement('a');
  link.href = url;
  link.download = file.fileName;
  link.click();
  URL.revokeObjectURL(url);
}

export const countKeys = {
  all: ['inventory', 'counts'] as const,
  list: (warehouse: number | undefined, openOnly: boolean) => ['inventory', 'counts', 'list', warehouse ?? 0, openOnly] as const,
  detail: (id: number) => ['inventory', 'counts', 'detail', id] as const,
  lines: (id: number, listNo: number) => ['inventory', 'counts', 'lines', id, listNo] as const,
  differences: (id: number, nonZero: boolean) => ['inventory', 'counts', 'differences', id, nonZero] as const,
  settlement: (id: number) => ['inventory', 'counts', 'settlement', id] as const,
  norms: ['inventory', 'counts', 'norms'] as const,
  groups: ['inventory', 'counts', 'groups'] as const,
  status: (year: number) => ['inventory', 'counts', 'report-status', year] as const,
  accuracy: (from: string, to: string, warehouse: number | undefined) => ['inventory', 'counts', 'report-accuracy', from, to, warehouse ?? 0] as const,
};

export const useCounts = (warehouse: number | undefined, openOnly: boolean) =>
  useQuery({
    queryKey: countKeys.list(warehouse, openOnly),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/inventory/counts', {
          params: { query: { ...(warehouse === undefined ? {} : { WarehouseId: warehouse }), OpenOnly: openOnly } },
          signal,
        }),
      ),
    placeholderData: keepPreviousData,
  });

export const useCount = (id: number | undefined) =>
  useQuery({
    queryKey: countKeys.detail(id ?? 0),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/counts/{id}', { params: { path: { id: id ?? 0 } }, signal })),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
  });

export const useListLines = (id: number | undefined, listNo: number | undefined) =>
  useQuery({
    queryKey: countKeys.lines(id ?? 0, listNo ?? 0),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/inventory/counts/{id}/lists/{listNo}/lines', {
          params: { path: { id: id ?? 0, listNo: listNo ?? 0 } },
          signal,
        }),
      ),
    enabled: id !== undefined && listNo !== undefined,
    placeholderData: keepPreviousData,
  });

export const useDifferences = (id: number | undefined, nonZeroOnly: boolean) =>
  useQuery({
    queryKey: countKeys.differences(id ?? 0, nonZeroOnly),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/inventory/counts/{id}/differences', {
          params: { path: { id: id ?? 0 }, query: { nonZeroOnly } },
          signal,
        }),
      ),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
  });

export const useSettlement = (id: number | undefined) =>
  useQuery({
    queryKey: countKeys.settlement(id ?? 0),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/counts/{id}/settlement', { params: { path: { id: id ?? 0 } }, signal })),
    enabled: id !== undefined,
    placeholderData: keepPreviousData,
  });

export const useShrinkageNorms = () =>
  useQuery({
    queryKey: countKeys.norms,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/shrinkage-norms', { signal })),
  });

export const useConfusableGroups = () =>
  useQuery({
    queryKey: countKeys.groups,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/confusable-groups', { signal })),
  });

export const useStatusReport = (year: number) =>
  useQuery({
    queryKey: countKeys.status(year),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/inventory/reports/inventory-status', { params: { query: { year } }, signal })),
    placeholderData: keepPreviousData,
  });

export const useAccuracy = (from: string, to: string, warehouse: number | undefined) =>
  useQuery({
    queryKey: countKeys.accuracy(from, to, warehouse),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/inventory/reports/stock-accuracy', {
          params: { query: { From: from, To: to, ...(warehouse === undefined ? {} : { WarehouseId: warehouse }) } },
          signal,
        }),
      ),
    enabled: from !== '' && to !== '' && from <= to,
    placeholderData: keepPreviousData,
  });

export const useItemGroups = () =>
  useQuery({
    queryKey: ['core', 'items', 'lookups'] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/items/lookups', { signal })),
    staleTime: 5 * 60_000,
  });

export const countsApi = {
  async save(body: SaveCount) {
    return unwrap(await api.POST('/api/inventory/counts', { body }));
  },
  async commission(id: number, members: Schemas['CommissionMemberInput'][]) {
    return unwrap(await api.PUT('/api/inventory/counts/{id}/commission', { params: { path: { id } }, body: { id, members } }));
  },
  async start(id: number, startDeclaration: string | null, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/start', { params: { path: { id } }, body: { id, startDeclaration, rowVersion } }));
  },
  async record(body: Schemas['RecordCountLine']) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/lines', { params: { path: { id: body.inventoryCountId } }, body }));
  },
  async recordScans(uid: string, listNo: number, lines: Schemas['TerminalCountLine'][]) {
    return unwrap(
      await api.POST('/api/inventory/terminal/counts/{uid}/lists/{listNo}/lines', {
        params: { path: { uid, listNo } },
        body: { uid, listNo, lines },
      }),
    );
  },
  async recount(body: Schemas['RequestRecount']) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/recount', { params: { path: { id: body.inventoryCountId } }, body }));
  },
  async closeList(id: number, listNo: number, reopen = false) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/lists/{listNo}/close', { params: { path: { id, listNo }, query: { reopen } } }));
  },
  async closeCounting(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/close-counting', { params: { path: { id } }, body: { id, rowVersion } }));
  },
  async cancel(id: number, reason: string, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/cancel', { params: { path: { id } }, body: { id, reason, rowVersion } }));
  },
  async propose(id: number) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/settlement/propose', { params: { path: { id } } }));
  },
  async settle(body: Schemas['SettleDifference']) {
    return unwrap(
      await api.PUT('/api/inventory/counts/{id}/differences/{differenceId}', {
        params: { path: { id: body.inventoryCountId, differenceId: body.id } },
        body,
      }),
    );
  },
  async savePair(body: Schemas['SaveSettlementPair']) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/settlement/pairs', { params: { path: { id: body.inventoryCountId } }, body }));
  },
  async deletePair(id: number, pairId: number) {
    return unwrap(await api.DELETE('/api/inventory/counts/{id}/settlement/pairs/{pairId}', { params: { path: { id, pairId } } }));
  },
  async completeSettlement(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/settlement/complete', { params: { path: { id } }, body: { id, rowVersion } }));
  },
  async reopenSettlement(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/settlement/reopen', { params: { path: { id } }, body: { id, rowVersion } }));
  },
  async approve(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/approve', { params: { path: { id } }, body: { id, rowVersion } }));
  },
  async depreciation(body: Schemas['SetDepreciationProposal']) {
    return unwrap(
      await api.PUT('/api/inventory/counts/{id}/differences/{differenceId}/depreciation', {
        params: { path: { id: body.inventoryCountId, differenceId: body.id } },
        body,
      }),
    );
  },
  async attach(id: number, kind: number, fileName: string, contentType: string, fileBase64: string) {
    return unwrap(
      await api.POST('/api/inventory/counts/{id}/documents', {
        params: { path: { id } },
        body: { id, kind, fileName, contentType, fileBase64 },
      }),
    );
  },
  async finalize(id: number, rowVersion: string) {
    return unwrap(await api.POST('/api/inventory/counts/{id}/finalize', { params: { path: { id } }, body: { id, rowVersion } }));
  },
  async printList(id: number, listNo: number) {
    return unwrap(await api.GET('/api/inventory/counts/{id}/lists/{listNo}/pdf', { params: { path: { id, listNo } } }));
  },
  async printMinutes(id: number) {
    return unwrap(await api.GET('/api/inventory/counts/{id}/minutes/pdf', { params: { path: { id } } }));
  },
  async saveNorm(body: Schemas['SaveShrinkageNorm']) {
    return unwrap(await api.POST('/api/inventory/shrinkage-norms', { body }));
  },
  async saveGroup(body: Schemas['SaveConfusableGroup']) {
    return unwrap(await api.POST('/api/inventory/confusable-groups', { body }));
  },
};
