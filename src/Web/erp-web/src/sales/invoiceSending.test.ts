import { describe, expect, it } from 'vitest';
import { cashPrefill } from '../finance/CashDocumentPage';
import { EInvStatus, InvoiceKind, InvoiceStatus, cashReceiptPath, invoiceActions } from './invoicesApi';

// Vanzari V5.6: trimiterea facturii si chitanta pornita din factura (v5-07).

const header = (status: number, currencyCode = 'RON', amountDue = 1331) => ({
  status,
  eInvoiceStatus: EInvStatus.toSend,
  invoiceKind: InvoiceKind.standard,
  advanceSettledAmount: '0',
  currencyCode,
  amountDue: String(amountDue),
});

describe('trimiterea si incasarea facturii (V5.6)', () => {
  it('se trimite doar factura emisa; chitanta doar pentru factura in lei validata, cu rest de plata', () => {
    expect(invoiceActions(header(InvoiceStatus.draft))).toMatchObject({ send: false, cash: false });
    expect(invoiceActions(header(InvoiceStatus.validated))).toMatchObject({ send: true, cash: true });
    expect(invoiceActions(header(InvoiceStatus.paid))).toMatchObject({ send: true, cash: false });
    expect(invoiceActions(header(InvoiceStatus.validated, 'EUR')).cash).toBe(false);
    expect(invoiceActions(header(InvoiceStatus.validated, 'RON', 0)).cash).toBe(false);
  });

  it('chitanta din factura poarta clientul, restul de plata si factura, iar documentul de casa le citeste', () => {
    const path = cashReceiptPath({ id: 42, number: 'FV 10247', partnerId: 9, partnerName: 'Market & Co SRL', amountDue: '1331.5' });
    expect(path.startsWith('/finante/trezorerie/casa/document?')).toBe(true);
    const params = new URLSearchParams(path.split('?')[1]);
    expect(Object.fromEntries(params)).toMatchObject({
      nou: '1',
      fel: '1',
      partener: '9',
      nume: 'Market & Co SRL',
      suma: '1331.50',
      factura: '42',
      numar: 'FV 10247',
    });
    expect(cashPrefill(params)).toEqual({ partnerId: 9, partnerName: 'Market & Co SRL', amount: '1331,50', invoiceId: 42, invoiceNo: 'FV 10247' });
  });

  it('fara client sau cu o suma gresita documentul de casa nu se precompleteaza', () => {
    expect(cashPrefill(new URLSearchParams('fel=1&suma=10'))).toBeUndefined();
    expect(cashPrefill(new URLSearchParams('partener=9&suma=abc'))).toBeUndefined();
    expect(cashPrefill(new URLSearchParams('partener=9&suma=10,123'))).toBeUndefined();
    expect(cashPrefill(new URLSearchParams('partener=9&suma=10'))).toEqual({ partnerId: 9, partnerName: '', amount: '10', invoiceId: null, invoiceNo: null });
  });
});
