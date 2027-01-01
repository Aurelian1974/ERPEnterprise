import { absDecimal, addDecimals, compareDecimals, decimalOf, subtractDecimals } from '../format/money';
import { keepPreviousData, useInfiniteQuery, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { TextKey } from '../i18n';
import type { components } from '../api/schema';
import { pagedQuery } from '../components/useListPage';
import { PAGE_SIZE } from '../partners/partnerApi';

// Importul și costurile de achiziție (02.04 A6): DVI-ul, datele de comerț exterior ale facturii și VIES, costurile NIR-ului de import, repartizarea (CA-NIR),
// dosarele de import și nomenclatoarele INS din Nucleu.

export type CustomsRow = components['schemas']['CustomsDeclarationRow'];
export type CustomsDetail = components['schemas']['CustomsDeclarationDetail'];
export type CustomsLine = components['schemas']['CustomsDeclarationLineDto'];
export type InvoiceTrade = components['schemas']['InvoiceTradeDto'];
export type ViesCheck = components['schemas']['ViesCheckDto'];
export type ReceiptLineCost = components['schemas']['ReceiptLineCostDto'];
export type LandedCostAllocation = components['schemas']['LandedCostAllocationDto'];
export type ImportShipment = components['schemas']['ImportShipmentDto'];
export type CnCode = components['schemas']['CnCodeDto'];
export type CnReviewRow = components['schemas']['CnReviewRowDto'];
export type NomenclatureBatch = components['schemas']['NomenclatureImportBatchDto'];
export type NomenclatureLine = components['schemas']['NomenclatureImportLineDto'];
export type TradeNomenclatures = components['schemas']['TradeNomenclaturesDto'];

export const CustomsStatus = { draft: 1, validated: 3, reversed: 4, cancelled: 9 } as const;
export const CUSTOMS_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.customs.status.1',
  3: 'purch.customs.status.3',
  4: 'purch.customs.status.4',
  9: 'purch.customs.status.9',
};
export const CUSTOMS_STATUS_PILL: Record<number, string> = { 1: 'pill warn', 3: 'pill ok', 4: 'pill off', 9: 'pill bad' };
export const VAT_MODE_LABEL: Record<number, TextKey> = { 1: 'purch.customs.vatMode.1', 2: 'purch.customs.vatMode.2' };

/** Componenta costului pe linia NIR-ului (A6 3.2). */
export const COMPONENT_LABEL: Record<number, TextKey> = {
  1: 'purch.cost.component.1',
  2: 'purch.cost.component.2',
  3: 'purch.cost.component.3',
  4: 'purch.cost.component.4',
  5: 'purch.cost.component.5',
  6: 'purch.cost.component.6',
  7: 'purch.cost.component.7',
  8: 'purch.cost.component.8',
  9: 'purch.cost.component.9',
};
/** Baza de repartizare (A6 3.4, S3 3.3). */
export const BASIS_LABEL: Record<number, TextKey> = {
  1: 'purch.cost.basis.1',
  2: 'purch.cost.basis.2',
  3: 'purch.cost.basis.3',
  4: 'purch.cost.basis.4',
  5: 'purch.cost.basis.5',
};
export const SHIPMENT_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.shipment.status.1',
  2: 'purch.shipment.status.2',
  3: 'purch.shipment.status.3',
  4: 'purch.shipment.status.4',
  5: 'purch.shipment.status.5',
  6: 'purch.shipment.status.6',
};
/** Propunerile importului INS: nou, eliminat, modificat; decizia: nedecis, acceptat, respins. */
export const CHANGE_LABEL: Record<number, TextKey> = { 1: 'nomen.ins.change.1', 2: 'nomen.ins.change.2', 3: 'nomen.ins.change.3' };
export const DECISION_LABEL: Record<number, TextKey> = { 0: 'nomen.ins.decision.0', 1: 'nomen.ins.decision.1', 2: 'nomen.ins.decision.2' };
export const REVIEW_REASON_LABEL: Record<number, TextKey> = { 1: 'nomen.cn.review.1', 2: 'nomen.cn.review.2', 3: 'nomen.cn.review.3' };

/** Rezumatul unui lot de import pe nomenclator și fel de schimbare, pentru capetele de grup ale ecranului a6-08. */
export function batchSummary(lines: readonly NomenclatureLine[]): { nomenclature: string; changeKind: number; total: number; nc8: number; decided: number }[] {
  const groups = new Map<string, { nomenclature: string; changeKind: number; total: number; nc8: number; decided: number }>();
  for (const line of lines) {
    const key = `${line.nomenclature}-${line.changeKind}`;
    const group = groups.get(key) ?? { nomenclature: line.nomenclature, changeKind: line.changeKind, total: 0, nc8: 0, decided: 0 };
    group.total += 1;
    if (line.kind === 5) group.nc8 += 1;
    if (line.decision !== 0) group.decided += 1;
    groups.set(key, group);
  }
  return [...groups.values()].sort((a, b) => a.nomenclature.localeCompare(b.nomenclature) || a.changeKind - b.changeKind);
}

/** Codul NC8 afișat ca în nomenclatorul oficial: „3919 10 80”. */
export function cnText(code: string | null | undefined): string {
  if (code === null || code === undefined) return '';
  return code.length === 8 ? `${code.slice(0, 4)} ${code.slice(4, 6)} ${code.slice(6)}` : code;
}

/** Diferența dintre taxa din DVI și cea propusă, peste 1 leu (avertizarea de pe linie, A6 4.2). */
export function dutyGap(line: CustomsLine): string | null {
  if (line.proposedDutyRon === null || line.proposedDutyRon === undefined) return null;
  const gap = subtractDecimals(addDecimals(line.dutyRon, line.additionalDutyRon), line.proposedDutyRon, line.proposedAdditionalRon);
  return compareDecimals(absDecimal(gap), '1') > 0 ? gap : null;
}

export const importKeys = {
  all: ['purchasing', 'import'] as const,
  customsPage: (search: string, page: number) => ['purchasing', 'import', 'customs', 'register', search.trim(), page] as const,
  customsDetail: (id: number) => ['purchasing', 'import', 'customs', id] as const,
  trade: (invoiceId: number) => ['purchasing', 'import', 'trade', invoiceId] as const,
  costs: (receiptId: number) => ['purchasing', 'import', 'costs', receiptId] as const,
  costReceipts: (text: string) => ['purchasing', 'import', 'cost-receipts', text] as const,
  costLinesAll: ['purchasing', 'import', 'cost-lines'] as const,
  costLines: (invoiceId: number) => ['purchasing', 'import', 'cost-lines', invoiceId] as const,
  shipments: ['purchasing', 'import', 'shipments'] as const,
  shipment: (id: number) => ['purchasing', 'import', 'shipments', 'detail', id] as const,
  rates: (cn: string) => ['purchasing', 'import', 'rates', cn] as const,
  groups: ['purchasing', 'import', 'country-groups'] as const,
  cn: (query: string, parent: string) => ['core', 'cn', query, parent] as const,
  review: ['core', 'cn', 'review'] as const,
  cnHistory: (key: string) => ['core', 'cn', 'history', key] as const,
  nomenclatures: ['core', 'trade-nomenclatures'] as const,
  batch: (id: number) => ['core', 'nomenclature-import', id] as const,
};

/** Cererea unei pagini (de la 1) a registrului DVI, cu textul căutat pe server. */
export const customsQuery = (search: string, page: number) => ({
  ...(search.trim() === '' ? {} : { Search: search.trim() }),
  Skip: (page - 1) * PAGE_SIZE,
  Take: PAGE_SIZE,
});

/** Registrul DVI (a6-01), pe pagini, căutat pe server după număr, MRN sau furnizor. */
export function useCustomsDeclarations(search: string, page: number) {
  return useQuery({
    queryKey: importKeys.customsPage(search, page),
    ...pagedQuery(page),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/purchasing/customs-declarations/register', { params: { query: customsQuery(search, page) }, signal })),
  });
}

export type CostReceipt = components['schemas']['CostSourceReceipt'];

/** Câte documente aduce o pagină a listelor de alegere; restul se găsesc prin căutare sau, la NIR-uri, cu „Arată mai multe”. */
const COST_PAGE = 50;
const costQuery = (text: string, skip = 0) => ({ ...(text === '' ? {} : { Search: text }), Skip: skip, Take: COST_PAGE });

/** Documentele din care se aleg costurile (a6-02, a6-03), căutate pe server printre toate cele pe care serverul le acceptă. */
export const costSources = {
  async invoices(text: string) {
    return unwrap(await api.GET('/api/purchasing/cost-sources/invoices', { params: { query: costQuery(text) } }));
  },
  async declarations(text: string) {
    return unwrap(await api.GET('/api/purchasing/cost-sources/customs-declarations', { params: { query: costQuery(text) } }));
  },
};

export function useCostReceipts(text: string) {
  return useInfiniteQuery({
    queryKey: importKeys.costReceipts(text),
    queryFn: async ({ pageParam, signal }) =>
      unwrap(await api.GET('/api/purchasing/cost-sources/receipts', { params: { query: costQuery(text, pageParam) }, signal })),
    initialPageParam: 0,
    getNextPageParam: (last, pages) => {
      const loaded = pages.length * COST_PAGE;
      return last.rows.length === COST_PAGE && loaded < last.total ? loaded : undefined;
    },
    // La altă căutare rămân la vedere rândurile dinainte până vin cele noi (UI-12).
    placeholderData: keepPreviousData,
  });
}

export type CostLine = components['schemas']['CostInvoiceLine'];

/** Documentul care a consumat o linie de cost: NIR-ul de import sau repartizarea CA. */
export const CostConsumer = { receipt: 1, landedCost: 2 } as const;

/** Liniile de cost de achiziție ale facturii alese (a6-02, a6-03), cu documentul care a consumat fiecare linie. */
export function useCostLines(invoiceId: number | null) {
  return useQuery({
    queryKey: importKeys.costLines(invoiceId ?? 0),
    enabled: invoiceId !== null,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/purchasing/cost-sources/invoices/{id}/lines', { params: { path: { id: invoiceId ?? 0 } }, signal })),
    // La altă factură rămân la vedere liniile dinainte până vin cele noi (UI-12); cât sunt cele vechi, nu se pot bifa.
    placeholderData: keepPreviousData,
    // Ce e repartizat se schimbă la fiecare salvare: o factură aleasă din nou își citește liniile de pe server, nu din memorie.
    gcTime: 0,
  });
}

export function useCustomsDeclaration(id: number | undefined) {
  return useQuery({
    queryKey: importKeys.customsDetail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/customs-declarations/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useInvoiceTrade(invoiceId: number | undefined) {
  return useQuery({
    queryKey: importKeys.trade(invoiceId ?? 0),
    enabled: invoiceId !== undefined,
    // `null`: factura nu are date de comerț exterior (furnizorul din România).
    queryFn: async ({ signal }): Promise<InvoiceTrade | null> =>
      unwrap(await api.GET('/api/purchasing/invoices/{id}/trade', { params: { path: { id: invoiceId ?? 0 } }, signal })),
  });
}

export function useReceiptCosts(receiptId: number | undefined) {
  return useQuery({
    queryKey: importKeys.costs(receiptId ?? 0),
    enabled: receiptId !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/receipts/{id}/costs', { params: { path: { id: receiptId ?? 0 } }, signal })),
  });
}

export function useImportShipments(openOnly: boolean) {
  return useQuery({
    queryKey: [...importKeys.shipments, openOnly],
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/import-shipments', { params: { query: { openOnly } }, signal })),
  });
}

export function useImportShipment(id: number | undefined) {
  return useQuery({
    queryKey: importKeys.shipment(id ?? 0),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/import-shipments/{id}', { params: { path: { id: id ?? 0 } }, signal })),
    enabled: id !== undefined,
  });
}

export function useDutyRates(cnCode: string) {
  return useQuery({
    queryKey: importKeys.rates(cnCode),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/customs-duty-rates', { params: { query: cnCode === '' ? {} : { cnCode } }, signal })),
    placeholderData: (previous) => previous,
  });
}

export function useCountryGroups() {
  return useQuery({ queryKey: importKeys.groups, queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/customs-country-groups', { signal })) });
}

export function useCnCodes(query: string, parentKey: string) {
  return useQuery({
    queryKey: importKeys.cn(query, parentKey),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/core/cn-codes', {
          params: { query: { ...(query === '' ? {} : { Query: query }), ...(parentKey === '' ? {} : { ParentKey: parentKey }), Top: 200 } },
          signal,
        }),
      ),
  });
}

/** Perioadele unei chei din nomenclatura combinata (istoricul NC8). */
export function useCnHistory(key: string) {
  return useQuery({
    queryKey: importKeys.cnHistory(key),
    enabled: key !== '',
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/cn-codes/{key}/history', { params: { path: { key } }, signal })),
  });
}

export function useCnReview() {
  return useQuery({ queryKey: importKeys.review, queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/cn-codes/review', { signal })) });
}

export function useTradeNomenclatures() {
  return useQuery({ queryKey: importKeys.nomenclatures, queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/trade-nomenclatures', { signal })) });
}

export function useNomenclatureBatch(id: number | undefined) {
  return useQuery({
    queryKey: importKeys.batch(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/trade-nomenclatures/imports/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export const importApi = {
  async saveCustoms(body: components['schemas']['SaveCustomsDeclaration']) {
    return unwrap(await api.PUT('/api/purchasing/customs-declarations/{id}', { params: { path: { id: body.id } }, body }));
  },
  async saveTrade(invoiceId: number, body: components['schemas']['InvoiceTradeSave']) {
    return unwrap(await api.PUT('/api/purchasing/invoices/{id}/trade', { params: { path: { id: invoiceId } }, body }));
  },
  async saveDutyRate(body: components['schemas']['SaveCustomsDutyRate']) {
    return unwrap(await api.POST('/api/purchasing/customs-duty-rates', { body }));
  },
  async saveCountryGroup(body: components['schemas']['SaveCustomsCountryGroup']) {
    return unwrap(await api.POST('/api/purchasing/customs-country-groups', { body }));
  },
  async saveShipment(body: components['schemas']['SaveImportShipment']) {
    return unwrap(await api.POST('/api/purchasing/import-shipments', { body }));
  },
  async generateCustoms(invoiceId: number, mrn: string, declarationDate: string, customsExchangeRate: number, vatPaymentMode: number) {
    return unwrap(
      await api.POST('/api/purchasing/customs-declarations/generate', {
        body: { invoiceId, mrn: mrn.trim(), declarationDate, customsExchangeRate: decimalOf(customsExchangeRate), vatPaymentMode },
      }),
    );
  },
  async validateCustoms(id: number) {
    return unwrap(await api.POST('/api/purchasing/customs-declarations/{id}/validate', { params: { path: { id } } }));
  },
  async reverseCustoms(id: number) {
    return unwrap(await api.POST('/api/purchasing/customs-declarations/{id}/reverse', { params: { path: { id } } }));
  },
  async checkVies(invoiceId: number) {
    return unwrap(await api.POST('/api/purchasing/invoices/{id}/vies', { params: { path: { id: invoiceId } } }));
  },
  async keepReverseCharge(invoiceId: number, reason: string) {
    return unwrap(
      await api.POST('/api/purchasing/invoices/{id}/keep-reverse-charge', { params: { path: { id: invoiceId } }, body: { invoiceId, reason: reason.trim() } }),
    );
  },
  async applyImportCosts(receiptId: number, declarationId: number | null, costLines: { invoiceLineId: number; component: number }[]) {
    return unwrap(
      await api.POST('/api/purchasing/receipts/{id}/import-costs', {
        params: { path: { id: receiptId } },
        body: { receiptId, declarationId, costLines: costLines.map((c) => ({ ...c, basis: null })) },
      }),
    );
  },
  async allocate(invoiceId: number, invoiceLineIds: number[], receiptIds: number[], component: number, basis: number | null) {
    return unwrap(
      await api.POST('/api/purchasing/landed-costs', {
        body: { invoiceId, invoiceLineIds, receiptIds, component, basis, manualAmounts: null, allocationDate: null },
      }),
    );
  },
  async analyzeNomenclatures(year: number, fileName: string, fileBase64: string, nomenclatures: string[]) {
    return unwrap(await api.POST('/api/core/trade-nomenclatures/imports', { body: { year, fileName, fileBase64, nomenclatures } }));
  },
  async decideNomenclature(
    batchId: number,
    lineId: number | null,
    nomenclature: string | null,
    changeKind: number | null,
    decision: number,
    reason: string | null,
    replacementCode: string | null,
    reviewItems: boolean,
  ) {
    return unwrap(
      await api.POST('/api/core/trade-nomenclatures/imports/{id}/decisions', {
        params: { path: { id: batchId } },
        body: { batchId, lineId, nomenclature, changeKind, decision, reason, replacementCode, reviewItems },
      }),
    );
  },
  async applyNomenclatures(batchId: number) {
    return unwrap(await api.POST('/api/core/trade-nomenclatures/imports/{id}/apply', { params: { path: { id: batchId } } }));
  },
  async saveDeliveryTermFlags(code: string, mainCarriagePaidBySeller: boolean, insurancePaidBySeller: boolean) {
    return unwrap(
      await api.PUT('/api/core/trade-nomenclatures/delivery-terms/{code}', {
        params: { path: { code } },
        body: { code, mainCarriagePaidBySeller, insurancePaidBySeller },
      }),
    );
  },
};
