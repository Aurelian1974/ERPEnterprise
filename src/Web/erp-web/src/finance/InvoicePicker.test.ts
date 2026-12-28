import { describe, expect, it } from 'vitest';
import { invoiceChoices, invoiceRef, invoiceText } from './InvoicePicker';
import type { OpenItem } from './settlementApi';

const item = (id: number, role: number, kind: number, open: string, extra: Partial<OpenItem> = {}): OpenItem => ({
  openItemId: id,
  role,
  kind,
  sourceDocumentType: 'Sales.Invoice',
  sourceDocumentId: id,
  documentNo: `F-${id}`,
  documentDate: '2026-11-01',
  dueDate: '2026-11-15',
  nextDueDate: '2026-11-15',
  currencyCode: 'RON',
  amount: open,
  openAmount: open,
  isDisputed: false,
  disputeNote: null,
  isBlockedForPayment: false,
  eInvoiceStatus: 2,
  isVatOnCollection: false,
  vatAmount: '0.00',
  vatNonExigibleRon: '0.00',
  closedAt: null,
  supplierDocNo: null,
  rowVersion: 'AA==',
  ...extra,
});

describe('invoiceChoices', () => {
  it('offers the receivables of a customer or the payables of a supplier, never payments', () => {
    const items = [item(1, 1, 1, '100.00'), item(2, 1, 5, '-50.00'), item(3, 1, 2, '-20.00'), item(4, 2, 1, '-300.00'), item(5, 2, 5, '40.00')];
    expect(invoiceChoices(items, 1).map((i) => i.openItemId)).toEqual([1]);
    expect(invoiceChoices(items, 2).map((i) => i.openItemId)).toEqual([4]);
  });

  it('labels an invoice with its rest and due date', () => {
    expect(invoiceText(item(4, 2, 1, '-1300.50'))).toBe('F-4 · rest 1.300,50 · scad. 15.11.2026');
    expect(invoiceText(item(1, 1, 1, '10.00', { isDisputed: true, currencyCode: 'EUR' }))).toBe('F-1 · rest 10,00 EUR · scad. 15.11.2026 · litigiu');
  });

  it('labels an invoice in instalments with its oldest unpaid instalment', () => {
    expect(invoiceText(item(4, 2, 1, '-10.00', { nextDueDate: '2026-12-15' }))).toBe('F-4 · rest 10,00 · scad. 15.12.2026');
  });

  it('names a supplier invoice by the number written on it, then by the internal one', () => {
    expect(invoiceText(item(4, 2, 1, '-10.00', { supplierDocNo: 'TR 77' }))).toBe('TR 77 (F-4) · rest 10,00 · scad. 15.11.2026');
  });

  it('recognizes the number written by the supplier, whatever the case, spaces and separators', () => {
    const items = [item(4, 2, 1, '-300.00', { supplierDocNo: 'TR-77/2026' }), item(5, 2, 1, '-20.00', { supplierDocNo: 'TR 78' })];
    expect(invoiceRef('TR-77/2026', items)).toEqual({ ref: 'OI:4' });
    expect(invoiceRef(' tr 77.2026 ', items)).toEqual({ ref: 'OI:4' });
    expect(invoiceRef('F-5', items)).toEqual({ ref: 'OI:5' });
    expect(invoiceRef('TR 7', items)).toEqual({ ref: 'TR 7' });
    expect(invoiceRef('-', items)).toEqual({ ref: '-' });
  });

  it('reads several numbers in the typed order, unless one of them is not an open invoice', () => {
    const items = [item(4, 2, 1, '-300.00', { supplierDocNo: 'TR 77' }), item(5, 2, 1, '-20.00'), item(6, 2, 1, '-20.00', { supplierDocNo: '12,5' })];
    expect(invoiceRef('F-5; tr77 , F-5,', items)).toEqual({ ref: 'OI:5,OI:4' });
    expect(invoiceRef(' TR 77, TR 99 ', items)).toEqual({ ref: 'TR 77, TR 99' });
    // Un numar care are el insusi virgula ramane al unei singure facturi.
    expect(invoiceRef('12,5', items)).toEqual({ ref: 'OI:6' });
  });

  it('does not guess when a typed number fits several open invoices, and says which one', () => {
    const items = [
      item(4, 2, 1, '-300.00', { supplierDocNo: '77' }),
      item(77, 2, 1, '-20.00', { documentNo: '7-7' }),
      item(8, 1, 1, '20.00', { documentNo: '77' }),
    ];
    expect(invoiceRef(' 77 ', items)).toEqual({ ambiguous: '77' });
    expect(invoiceRef('F-4, 7/7, TR 99', items)).toEqual({ ambiguous: '7/7' });
    expect(invoiceRef('77', items.slice(1))).toEqual({ ref: 'OI:77' });
  });

  it('recognizes a typed number of an open supplier invoice and keeps any other text', () => {
    const items = [item(1, 1, 1, '100.00'), item(4, 2, 1, '-300.00', { documentNo: 'ff-4' }), item(5, 2, 5, '40.00', { documentNo: 'PL-5' })];
    expect(invoiceRef(' FF-4 ', items)).toEqual({ ref: 'OI:4' });
    expect(invoiceRef('F-1', items)).toEqual({ ref: 'F-1' });
    expect(invoiceRef('PL-5', items)).toEqual({ ref: 'PL-5' });
    expect(invoiceRef(' FF-44 ', items)).toEqual({ ref: 'FF-44' });
    expect(invoiceRef('  ', items)).toEqual({ ref: '' });
  });
});
