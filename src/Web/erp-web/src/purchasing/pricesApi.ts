import { decimalOf } from '../format/money';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { parseDecimal } from './purchasingApi';

export type PriceListRow = components['schemas']['PriceListRow'];
export type PriceListDetail = components['schemas']['PriceListDetail'];
export type PriceListChange = components['schemas']['PriceListChange'];
export type ProposedPrice = components['schemas']['ProposedPrice'];
export type SavePriceList = components['schemas']['SaveSupplierPriceList'];
export type ImportResult = components['schemas']['SupplierImportDto'];
export type ImportFile = components['schemas']['ImportFile'];

/** Starile listei (A1 3.6): 1 ciorna · 2 activa · 3 expirata · 4 inlocuita. */
export const PriceListStatus = { draft: 1, active: 2, expired: 3, replaced: 4 } as const;

export const priceKeys = {
  all: ['purchasing', 'price-lists'] as const,
  list: (status: number | undefined) => ['purchasing', 'price-lists', 'list', status ?? 'all'] as const,
  detail: (id: number) => ['purchasing', 'price-lists', 'detail', id] as const,
};

export function usePriceLists(status: number | undefined) {
  return useQuery({
    queryKey: priceKeys.list(status),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/purchasing/price-lists', { params: { query: status === undefined ? {} : { Status: status } }, signal })),
  });
}

export function usePriceList(id: number | undefined) {
  return useQuery({
    queryKey: priceKeys.detail(id ?? 0),
    enabled: id !== undefined,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/purchasing/price-lists/{id}', { params: { path: { id: id ?? 0 } }, signal })),
  });
}

export const priceApi = {
  async save(body: SavePriceList) {
    return body.id === null
      ? unwrap(await api.POST('/api/purchasing/price-lists', { body }))
      : unwrap(await api.PUT('/api/purchasing/price-lists/{id}', { params: { path: { id: body.id } }, body }));
  },
  async remove(id: number) {
    return unwrap(await api.DELETE('/api/purchasing/price-lists/{id}', { params: { path: { id } } }));
  },
  async activate(id: number) {
    return unwrap(await api.POST('/api/purchasing/price-lists/{id}/activate', { params: { path: { id } } }));
  },
  async close(id: number, closedOn: string) {
    return unwrap(await api.POST('/api/purchasing/price-lists/{id}/close', { params: { path: { id } }, body: { closedOn } }));
  },
  async propose(partnerId: number, date: string, currencyCode: string, line: { itemVariantId: number; uomId: number; qty: number }) {
    const rows = unwrap(
      await api.POST('/api/purchasing/price-lists/propose', { body: { partnerId, date, currencyCode, lines: [{ ...line, qty: decimalOf(line.qty) }] } }),
    );
    return rows[0];
  },
  async template(this: void) {
    return unwrap(await api.GET('/api/purchasing/price-lists/import-template'));
  },
  async importFile(body: components['schemas']['ImportSupplierPriceList']) {
    return unwrap(await api.POST('/api/purchasing/price-lists/import', { body }));
  },
};

/** O linie in editare: valorile numerice ca text (format romanesc) pana la trimitere; perioada proprie a liniei se pastreaza neschimbata. */
export interface LineDraft {
  readonly key: number;
  readonly itemVariantId: number | null;
  /** Articolul variantei alese (pentru setul de UM); gol la liniile citite din server. */
  readonly itemId: number | null;
  readonly variantLabel: string;
  readonly uomId: number | null;
  readonly minQty: string;
  readonly unitPrice: string;
  readonly discountPct: string;
  readonly validFrom: string | null;
  readonly validTo: string | null;
}

export interface HeaderDraft {
  readonly id: number | null;
  readonly partnerId: number | null;
  readonly partnerName: string;
  readonly code: string;
  readonly name: string;
  readonly currencyCode: string;
  readonly pricesIncludeVat: boolean;
  readonly validFrom: string;
  readonly validTo: string;
  readonly notes: string;
  readonly status: number;
  readonly rowVersion: string | null;
}

export interface ListDraft {
  readonly header: HeaderDraft;
  readonly lines: readonly LineDraft[];
}

let nextKey = 1;
export const newKey = () => nextKey++;

export const emptyLine = (): LineDraft => ({
  key: newKey(),
  itemVariantId: null,
  itemId: null,
  variantLabel: '',
  uomId: null,
  minQty: '0',
  unitPrice: '',
  discountPct: '0',
  validFrom: null,
  validTo: null,
});

export function newDraft(today: string): ListDraft {
  return {
    header: {
      id: null,
      partnerId: null,
      partnerName: '',
      code: '',
      name: '',
      currencyCode: 'RON',
      pricesIncludeVat: false,
      validFrom: today,
      validTo: '',
      notes: '',
      status: PriceListStatus.draft,
      rowVersion: null,
    },
    lines: [emptyLine()],
  };
}

const text = (value: number | string) => String(value).replace('.', ',');

export function draftOfList(detail: PriceListDetail): ListDraft {
  const h = detail.header;
  return {
    header: {
      id: h.id,
      partnerId: h.partnerId,
      partnerName: h.partnerName,
      code: h.code,
      name: h.name,
      currencyCode: h.currencyCode,
      pricesIncludeVat: h.pricesIncludeVat,
      validFrom: h.validFrom,
      validTo: h.validTo ?? '',
      notes: h.notes ?? '',
      status: h.status,
      rowVersion: h.rowVersion,
    },
    lines: detail.lines.map((l) => ({
      key: newKey(),
      itemVariantId: l.itemVariantId,
      itemId: null,
      variantLabel: `${l.variantCode} · ${l.variantName}`,
      uomId: l.uomId,
      minQty: text(l.minQty),
      unitPrice: text(l.unitPrice),
      discountPct: text(l.discountPct),
      validFrom: l.validFrom,
      validTo: l.validTo,
    })),
  };
}

/** „Copiaza ca lista noua”: aceleasi linii, fara cod, ca ciorna; furnizorul si moneda raman, perioada incepe azi. */
export function copyOfList(source: ListDraft, today: string): ListDraft {
  return {
    header: { ...source.header, id: null, code: '', rowVersion: null, status: PriceListStatus.draft, validFrom: today, validTo: '' },
    lines: source.lines.map((l) => ({ ...l, key: newKey(), validFrom: null, validTo: null })),
  };
}

export type ListErrors = {
  header: Partial<Record<'partnerId' | 'code' | 'name' | 'currencyCode' | 'validFrom' | 'validTo', 'required' | 'order'>>;
  lines: Map<number, Partial<Record<'variant' | 'uom' | 'minQty' | 'unitPrice' | 'discountPct' | 'duplicate', true>>>;
};

/** Validarea de pe client, inainte de trimitere: campurile obligatorii, numerele, perioada si pragurile duble (53006). */
export function validateList(d: ListDraft): ListErrors {
  const header: ListErrors['header'] = {};
  if (d.header.partnerId === null) header.partnerId = 'required';
  if (d.header.code.trim() === '') header.code = 'required';
  if (d.header.name.trim() === '') header.name = 'required';
  if (d.header.currencyCode.trim() === '') header.currencyCode = 'required';
  if (d.header.validFrom === '') header.validFrom = 'required';
  if (d.header.validTo !== '' && d.header.validFrom !== '' && d.header.validTo < d.header.validFrom) header.validTo = 'order';
  const lines: ListErrors['lines'] = new Map();
  const seen = new Set<string>();
  for (const l of d.lines) {
    const errors: Partial<Record<'variant' | 'uom' | 'minQty' | 'unitPrice' | 'discountPct' | 'duplicate', true>> = {};
    if (l.itemVariantId === null) errors.variant = true;
    if (l.uomId === null) errors.uom = true;
    if (Number.isNaN(parseDecimal(l.minQty))) errors.minQty = true;
    if (Number.isNaN(parseDecimal(l.unitPrice))) errors.unitPrice = true;
    const discount = parseDecimal(l.discountPct);
    if (Number.isNaN(discount) || discount > 100) errors.discountPct = true;
    const id = `${l.itemVariantId}|${l.uomId}|${parseDecimal(l.minQty)}|${l.validFrom ?? ''}`;
    if (l.itemVariantId !== null && l.uomId !== null) {
      if (seen.has(id)) errors.duplicate = true;
      seen.add(id);
    }
    if (Object.keys(errors).length > 0) lines.set(l.key, errors);
  }
  return { header, lines };
}

export const hasErrors = (e: ListErrors) => Object.keys(e.header).length > 0 || e.lines.size > 0;

export function toSaveList(d: ListDraft): SavePriceList {
  const h = d.header;
  return {
    id: h.id,
    partnerId: h.partnerId ?? 0,
    code: h.code.trim(),
    name: h.name.trim(),
    currencyCode: h.currencyCode,
    pricesIncludeVat: h.pricesIncludeVat,
    validFrom: h.validFrom,
    validTo: h.validTo === '' ? null : h.validTo,
    sourceQuotationId: null,
    notes: h.notes.trim() === '' ? null : h.notes.trim(),
    lines: d.lines.map((l) => ({
      itemVariantId: l.itemVariantId ?? 0,
      uomId: l.uomId ?? 0,
      minQty: decimalOf(parseDecimal(l.minQty)),
      unitPrice: decimalOf(parseDecimal(l.unitPrice)),
      discountPct: decimalOf(parseDecimal(l.discountPct)),
      validFrom: l.validFrom,
      validTo: l.validTo,
    })),
    rowVersion: h.rowVersion,
  };
}

/** Pretul cu 4 zecimale, cantitatea fara zecimale inutile (format romanesc, UI-05). */
export const priceText = (value: number | string) =>
  new Intl.NumberFormat('ro-RO', { minimumFractionDigits: 4, maximumFractionDigits: 4 }).format(Number(value));
export const qtyText = (value: number | string) => new Intl.NumberFormat('ro-RO', { maximumFractionDigits: 6 }).format(Number(value));

/** Fisierul ales → continutul in base64, pentru comenzile de import. */
export async function fileToBase64(file: File): Promise<string> {
  const bytes = new Uint8Array(await file.arrayBuffer());
  let binary = '';
  for (let i = 0; i < bytes.length; i += 0x8000) binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(binary);
}

/** Salveaza continutul base64 al unui fisier primit de la server (sablonul de import) prin browser. */
export function downloadFile(file: ImportFile) {
  const bytes = Uint8Array.from(atob(file.content), (c) => c.charCodeAt(0));
  const url = URL.createObjectURL(new Blob([bytes], { type: file.contentType }));
  const link = document.createElement('a');
  link.href = url;
  link.download = file.fileName;
  link.click();
  URL.revokeObjectURL(url);
}
