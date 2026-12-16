import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { usePreview } from '../components/usePreview';
import { unwrap } from '../api/problem';
import type { TextKey } from '../i18n';
import type { components } from '../api/schema';
import { decimalOf, decimalOrNull } from '../format/money';

// Necesar și oferte (02.04 A2): referatele cu aprobarea pe niveluri, necesarul de aprovizionare, cererile de ofertă, ofertele furnizorilor,
// compararea cu atribuirea și regulile de aprobare.

type S = components['schemas'];
export type RequestRow = S['PurchaseRequestRow'];
export type RequestDetail = S['PurchaseRequestDetail'];
export type RequestLine = S['PurchaseRequestLineDto'];
export type NeedRow = S['PurchaseNeedRow'];
export type NeedDetail = S['PurchaseNeedDetail'];
export type NeedLine = S['PurchaseNeedLineDto'];
export type RfqRow = S['RfqRow'];
export type RfqDetail = S['RfqDetail'];
export type QuotationRow = S['QuotationRow'];
export type QuotationDetail = S['QuotationDetail'];
export type Comparison = S['QuotationComparison'];
export type ComparisonLine = S['ComparisonLine'];
export type AwardInput = S['AwardInput'];
export type ApprovalRule = S['PurchaseApprovalRuleDto'];
export type ApprovalRuleInput = S['PurchaseApprovalRuleInput'];

export const RequestStatus = { draft: 1, pending: 2, approved: 3, closed: 4, rejected: 7, cancelled: 9 } as const;
export const REQUEST_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.req.status.1',
  2: 'purch.req.status.2',
  3: 'purch.req.status.3',
  4: 'purch.req.status.4',
  7: 'purch.req.status.7',
  9: 'purch.req.status.9',
};
export const NEED_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.need.status.1',
  3: 'purch.need.status.3',
  4: 'purch.need.status.4',
  9: 'purch.need.status.9',
};
export const NEED_ORIGIN_LABEL: Record<number, TextKey> = {
  1: 'purch.need.origin.1',
  2: 'purch.need.origin.2',
  3: 'purch.need.origin.3',
  4: 'purch.need.origin.4',
};
export const NEED_ACTION_LABEL: Record<number, TextKey> = { 1: 'purch.need.action.1', 2: 'purch.need.action.2', 3: 'purch.need.action.3' };
export const RfqStatus = { draft: 1, sent: 3, closed: 4, awarded: 5, cancelled: 9 } as const;
export const RFQ_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.rfq.status.1',
  3: 'purch.rfq.status.3',
  4: 'purch.rfq.status.4',
  5: 'purch.rfq.status.5',
  9: 'purch.rfq.status.9',
};
export const RFQ_SUPPLIER_LABEL: Record<number, TextKey> = {
  1: 'purch.rfq.supplier.1',
  2: 'purch.rfq.supplier.2',
  3: 'purch.rfq.supplier.3',
  4: 'purch.rfq.supplier.4',
  5: 'purch.rfq.supplier.5',
};
export const QUOTE_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.quote.status.1',
  3: 'purch.quote.status.3',
  4: 'purch.quote.status.4',
  5: 'purch.quote.status.5',
  6: 'purch.quote.status.6',
  8: 'purch.quote.status.8',
  9: 'purch.quote.status.9',
};
/** Culorile stărilor: ciornă / de lucru (warn), bune (ok), închise (off), respinse sau anulate (bad). */
export const STATUS_PILL: Record<number, string> = {
  1: 'pill warn',
  2: 'pill warn',
  3: 'pill ok',
  4: 'pill off',
  5: 'pill ok',
  6: 'pill bad',
  7: 'pill bad',
  8: 'pill off',
  9: 'pill bad',
};

/** Liniile rămase în referat, cu cantitatea aprobată (sau cerută) și prețul estimat, fără cele respinse (A2 3.1). */
export const valueLines = (lines: readonly RequestLine[]) =>
  lines.filter((l) => l.lineStatus === 1).map((l) => ({ qty: l.approvedQty ?? l.qty, estimatedUnitPrice: l.estimatedUnitPrice }));

/** Valoarea referatului după micșorările din formular, calculată de server ca la decizie; null = nimic schimbat, deci valoarea din antet. */
export function useRequestValue(lines: readonly RequestLine[] | null) {
  return usePreview(['purchasing', 'request-value'], lines === null ? null : { lines: valueLines(lines) }, async (body, signal) => {
    const result = unwrap(await api.POST('/api/purchasing/requests/value-preview', { body, signal }));
    return result.estimatedValueRon;
  });
}

/** Atribuirea implicită: cea mai bună ofertă pe fiecare linie, pentru toată cantitatea (punctul de plecare al ecranului a2-05). */
export function bestSelection(comparison: Comparison): AwardInput[] {
  return comparison.lines.flatMap((l) =>
    l.bestQuotationLineId === null || l.bestQuotationLineId === undefined
      ? []
      : [{ rfqLineId: l.rfqLineId, quotationLineId: l.bestQuotationLineId, qty: l.qty, reason: null }],
  );
}

/** Selecția salvată (cantitățile atribuite din comparare), sau cea mai bună ofertă dacă nu e nimic atribuit. */
export function currentSelection(comparison: Comparison): AwardInput[] {
  const saved = comparison.lines.flatMap((l) =>
    l.candidates
      .filter((c) => Number(c.awardedQty) > 0)
      .map((c) => ({ rfqLineId: l.rfqLineId, quotationLineId: c.quotationLineId, qty: c.awardedQty, reason: null })),
  );
  return saved.length > 0 ? saved : bestSelection(comparison);
}

/** Alege o ofertă pe linie (toată cantitatea), păstrând motivul scris. */
export function pick(selection: readonly AwardInput[], line: ComparisonLine, quotationLineId: number): AwardInput[] {
  const reason = selection.find((s) => s.rfqLineId === line.rfqLineId)?.reason ?? null;
  return [...selection.filter((s) => s.rfqLineId !== line.rfqLineId), { rfqLineId: line.rfqLineId, quotationLineId, qty: line.qty, reason }];
}

export const needsKeys = {
  all: ['purchasing', 'a2'] as const,
  requests: (onlyMine: boolean) => ['purchasing', 'a2', 'requests', onlyMine] as const,
  request: (id: number) => ['purchasing', 'a2', 'request', id] as const,
  needs: ['purchasing', 'a2', 'needs'] as const,
  need: (id: number) => ['purchasing', 'a2', 'need', id] as const,
  rfqs: ['purchasing', 'a2', 'rfqs'] as const,
  rfq: (id: number) => ['purchasing', 'a2', 'rfq', id] as const,
  quotations: (rfqId: number | undefined) => ['purchasing', 'a2', 'quotations', rfqId ?? 0] as const,
  quotation: (id: number) => ['purchasing', 'a2', 'quotation', id] as const,
  comparison: (id: number) => ['purchasing', 'a2', 'comparison', id] as const,
  rules: (documentType: string) => ['purchasing', 'a2', 'rules', documentType] as const,
};

export function useRequests(onlyMine: boolean) {
  return useQuery({
    queryKey: needsKeys.requests(onlyMine),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/requests', { params: { query: { OnlyMine: onlyMine } }, signal })),
  });
}

export function useRequest(id: number | undefined) {
  return useQuery({
    queryKey: needsKeys.request(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/requests/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useNeeds() {
  return useQuery({
    queryKey: needsKeys.needs,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/needs', { params: { query: {} }, signal })),
  });
}

export function useNeed(id: number | undefined) {
  return useQuery({
    queryKey: needsKeys.need(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/needs/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useRfqs() {
  return useQuery({
    queryKey: needsKeys.rfqs,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/rfqs', { params: { query: {} }, signal })),
  });
}

export function useRfq(id: number | undefined) {
  return useQuery({
    queryKey: needsKeys.rfq(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/rfqs/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export function useQuotations(rfqId: number | undefined) {
  return useQuery({
    queryKey: needsKeys.quotations(rfqId),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/purchasing/quotations', {
          params: { query: rfqId === undefined ? {} : { rfqId } },
          signal,
        }),
      ),
  });
}

export function useQuotation(id: number | undefined) {
  return useQuery({
    queryKey: needsKeys.quotation(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/quotations/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Compararea cu selecția dată (nesalvată); fără selecție, cea salvată. */
export function useComparison(rfqId: number | undefined, selection: readonly AwardInput[] | undefined) {
  return useQuery({
    queryKey: [...needsKeys.comparison(rfqId ?? 0), selection ?? null],
    enabled: rfqId !== undefined,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.POST('/api/purchasing/rfqs/{id}/comparison', {
          params: { path: { id: rfqId ?? 0 } },
          body: { rfqId: rfqId ?? 0, selection: selection === undefined ? null : [...selection] },
          signal,
        }),
      ),
  });
}

/** Rolurile și utilizatorii activi ai firmei, pentru alegerea aprobatorului unei reguli (a2-06). */
export function useApproverOptions() {
  return useQuery({
    queryKey: [...needsKeys.all, 'approvers'] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/approval-rules/approvers', { signal })),
  });
}

export function useApprovalRules(documentType: string) {
  return useQuery({
    queryKey: needsKeys.rules(documentType),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/approval-rules', { params: { query: { DocumentType: documentType } }, signal })),
  });
}

export const needsApi = {
  saveRequest: async (body: S['SavePurchaseRequest']) =>
    body.id === null
      ? unwrap(await api.POST('/api/purchasing/requests', { body }))
      : unwrap(await api.PUT('/api/purchasing/requests/{id}', { params: { path: { id: body.id } }, body })),
  saveRfq: async (body: S['SaveRfq']) => unwrap(await api.POST('/api/purchasing/rfqs', { body })),
  saveQuotation: async (body: S['SaveSupplierQuotation']) => unwrap(await api.POST('/api/purchasing/quotations', { body })),
  submitRequest: async (id: number) => unwrap(await api.POST('/api/purchasing/requests/{id}/submit', { params: { path: { id } } })),
  withdrawRequest: async (id: number) => unwrap(await api.POST('/api/purchasing/requests/{id}/withdraw', { params: { path: { id } } })),
  decideRequest: async (id: number, decision: number, comment: string | null, lines: S['ApprovalLineChange'][] | null) =>
    unwrap(await api.POST('/api/purchasing/requests/{id}/decide', { params: { path: { id } }, body: { id, decision, comment, lines } })),
  cancelRequest: async (id: number, reason: string) =>
    unwrap(await api.POST('/api/purchasing/requests/{id}/cancel', { params: { path: { id } }, body: { id, reason } })),
  calculateNeed: async (warehouseIds: number[]) =>
    unwrap(await api.POST('/api/purchasing/needs/calculate', { body: { warehouseIds, includeRequests: true, includeMinimum: true, includeMrp: true } })),
  saveNeedLine: async (line: NeedLine, changes: { qtyBase?: number; partnerId?: number | null; unitPrice?: number | null; action?: number }) =>
    unwrap(
      await api.PUT('/api/purchasing/needs/lines/{lineId}', {
        params: { path: { lineId: line.id } },
        body: {
          lineId: line.id,
          itemVariantId: line.itemVariantId ?? null,
          qtyBase: changes.qtyBase === undefined ? line.qtyBase : decimalOf(changes.qtyBase),
          partnerId: changes.partnerId === undefined ? (line.partnerId ?? null) : changes.partnerId,
          unitPrice: changes.unitPrice === undefined ? (line.unitPrice ?? null) : decimalOrNull(changes.unitPrice),
          currencyCode: line.currencyCode ?? null,
          purchaseUomId: line.purchaseUomId ?? null,
          uomFactor: line.uomFactor,
          action: changes.action ?? line.action,
          notes: line.notes ?? null,
        },
      }),
    ),
  codeNeedLine: async (lineId: number, itemVariantId: number) =>
    unwrap(
      await api.POST('/api/purchasing/needs/lines/{lineId}/code', {
        params: { path: { lineId } },
        body: { lineId, itemVariantId, purchaseUomId: null, uomFactor: null },
      }),
    ),
  closeRequestLine: async (requestId: number, lineId: number, reason: string) =>
    unwrap(await api.POST('/api/purchasing/requests/{id}/lines/{lineId}/close', { params: { path: { id: requestId, lineId } }, body: { reason } })),
  priceListFromQuotation: async (quotationId: number, code: string, name: string) =>
    unwrap(
      await api.POST('/api/purchasing/quotations/{id}/price-list', {
        params: { path: { id: quotationId } },
        body: { quotationId, code, name, validFrom: null, validTo: null },
      }),
    ),
  validateNeed: async (id: number) => unwrap(await api.POST('/api/purchasing/needs/{id}/validate', { params: { path: { id } } })),
  ordersFromNeed: async (id: number) => unwrap(await api.POST('/api/purchasing/needs/{id}/orders', { params: { path: { id } } })),
  rfqsFromNeed: async (id: number) => unwrap(await api.POST('/api/purchasing/needs/{id}/rfqs', { params: { path: { id } } })),
  inviteSupplier: async (rfqId: number, partnerId: number, contactEmail: string | null) =>
    unwrap(
      await api.POST('/api/purchasing/rfqs/{id}/suppliers', { params: { path: { id: rfqId } }, body: { rfqId, partnerId, contactEmail, language: 'ro' } }),
    ),
  sendRfq: async (id: number) => unwrap(await api.POST('/api/purchasing/rfqs/{id}/send', { params: { path: { id } } })),
  declineRfq: async (rfqId: number, partnerId: number, reason: string) =>
    unwrap(await api.POST('/api/purchasing/rfqs/{id}/decline', { params: { path: { id: rfqId } }, body: { rfqId, partnerId, reason } })),
  cancelRfq: async (id: number, reason: string, notifySuppliers = false) =>
    unwrap(await api.POST('/api/purchasing/rfqs/{id}/cancel', { params: { path: { id } }, body: { id, reason, notifySuppliers } })),
  importQuotation: async (content: string, replaceActive: boolean) =>
    unwrap(await api.POST('/api/purchasing/quotations/import', { body: { content, replaceActive } })),
  extendQuotation: async (id: number, validUntil: string, reason: string) =>
    unwrap(await api.POST('/api/purchasing/quotations/{id}/extend', { params: { path: { id } }, body: { id, validUntil, reason } })),
  saveAward: async (rfqId: number, awards: AwardInput[], thankRejectedSuppliers = false) =>
    unwrap(await api.POST('/api/purchasing/rfqs/{id}/award', { params: { path: { id: rfqId } }, body: { rfqId, awards, thankRejectedSuppliers } })),
  ordersFromAward: async (rfqId: number) => unwrap(await api.POST('/api/purchasing/rfqs/{id}/orders', { params: { path: { id: rfqId } } })),
  saveRules: async (documentType: string, rules: ApprovalRuleInput[]) =>
    unwrap(await api.PUT('/api/purchasing/approval-rules', { body: { documentType, rules } })),
};
