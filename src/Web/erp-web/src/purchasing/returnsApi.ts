import { decimalOf } from '../format/money';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { parseDecimal } from './purchasingApi';
import { unwrap } from '../api/problem';
import type { TextKey } from '../i18n';
import type { components } from '../api/schema';
import type { ReceiptLine } from './receiptsApi';
import { decimalForApi } from '../format/typedNumber';

export type ReturnRow = components['schemas']['SupplierReturnRow'];
export type ReturnDetail = components['schemas']['SupplierReturnDetail'];
export type ReturnLine = components['schemas']['SupplierReturnLineDto'];
export type SaveReturn = components['schemas']['SaveSupplierReturn'];

/** Starile returului la furnizor (A4 3.5). */
export const ReturnStatus = { draft: 1, validated: 3, reversed: 4, cancelled: 9 } as const;
export const RETURN_STATUS_LABEL: Record<number, TextKey> = {
  1: 'purch.return.status.1',
  3: 'purch.return.status.3',
  4: 'purch.return.status.4',
  9: 'purch.return.status.9',
};
export const RETURN_STATUS_PILL: Record<number, string> = { 1: 'pill warn', 3: 'pill ok', 4: 'pill off', 9: 'pill bad' };

export const returnKeys = {
  all: ['purchasing', 'returns'] as const,
  list: (receiptId: number | undefined) => ['purchasing', 'returns', 'list', receiptId ?? 0] as const,
  detail: (id: number) => ['purchasing', 'returns', 'detail', id] as const,
};

export function useReturns(receiptId?: number) {
  return useQuery({
    queryKey: returnKeys.list(receiptId),
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/purchasing/returns', {
          params: { query: receiptId === undefined ? {} : { ReceiptId: receiptId } },
          signal,
        }),
      ),
  });
}

export function useReturn(id: number | undefined) {
  return useQuery({
    queryKey: returnKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/returns/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

/** Numarul returului sau, in ciorna, „ciornă #id”. */
export function returnLabel(number: string | null | undefined, id: number): string {
  return number ?? `#${id}`;
}

/** Cantitatea de returnat din fiecare linie de NIR (UM-ul liniei; serverul o trece in UM de baza), din textul introdus; liniile goale sau zero nu se trimit. */
export function returnPicks(receiptId: number, lines: readonly ReceiptLine[], quantities: Readonly<Record<number, string>>) {
  return lines.flatMap((l) => {
    const value = parseDecimal(quantities[l.id] ?? '');
    return value > 0
      ? [
          {
            sourceDocumentType: 'Purchasing.GoodsReceipt',
            sourceDocumentId: receiptId,
            sourceLineId: l.id,
            qty: decimalOf(value),
            amount: null,
            amountRon: null,
          },
        ]
      : [];
  });
}

export const returnApi = {
  async generate(transactionTypeId: number, picks: ReturnType<typeof returnPicks>, reason: string) {
    return unwrap(
      await api.POST('/api/purchasing/returns/generate', {
        body: { transactionTypeId, picks, returnDate: null, reasonId: null, reason: reason.trim(), expectCreditNote: true, notes: null, qtyInReceiptUom: true },
      }),
    );
  },
  async save(body: SaveReturn) {
    return unwrap(
      body.id === null || body.id === undefined
        ? await api.POST('/api/purchasing/returns', { body })
        : await api.PUT('/api/purchasing/returns/{id}', { params: { path: { id: body.id } }, body }),
    );
  },
  async validate(id: number) {
    return unwrap(await api.POST('/api/purchasing/returns/{id}/validate', { params: { path: { id } } }));
  },
  async cancel(id: number) {
    return unwrap(await api.POST('/api/purchasing/returns/{id}/cancel', { params: { path: { id } } }));
  },
  /** Stornarea la data de azi (A4 4.11): retur nou, cu marfa înapoi în gestiune. */
  async reverse(id: number, reason: string) {
    return unwrap(await api.POST('/api/purchasing/returns/{id}/reverse', { params: { path: { id } }, body: { reversalDate: null, reason: reason.trim() } }));
  },
};

/** Ciorna salvata cu cantitatile modificate (UM-ul liniei); liniile din NIR isi pastreaza randul de urmarire. */
export function toSaveReturn(detail: ReturnDetail, quantities: Readonly<Record<number, string>>): SaveReturn {
  const h = detail.header;
  return {
    id: h.id,
    transactionTypeId: null,
    partnerId: h.partnerId,
    warehouseId: h.warehouseId,
    returnDate: h.returnDate,
    currencyCode: h.currencyCode,
    reasonId: h.reasonId,
    reason: h.reason,
    expectCreditNote: h.expectCreditNote,
    transportUit: h.transportUit,
    vehicleNo: h.vehicleNo,
    driverName: h.driverName,
    notes: h.notes,
    rowVersion: h.rowVersion,
    lines: detail.lines.map((l) => {
      const typed = quantities[l.id];
      const qty = typed === undefined ? l.qty : decimalForApi(typed);
      return {
        sourceTrackingId: l.sourceTrackingId,
        itemVariantId: l.itemVariantId,
        uomId: l.uomId,
        qty,
        lotId: l.lotId,
        serialId: l.serialId,
        unitPrice: l.sourceTrackingId === null ? l.unitPrice : null,
        vatRateId: l.sourceTrackingId === null ? l.vatRateId : null,
      };
    }),
  };
}
