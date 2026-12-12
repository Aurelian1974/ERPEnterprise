import { describe, expect, it } from 'vitest';
import { propertyVatRegimeKey } from '../sales/InvoicesPages';
import { optionAllowed, propertyVatBody } from './PropertyVatSection';

// Clasificarea imobilelor pentru TVA (02.15 M5.3, răspunsul 13 al contabilului): opțiunea numai pentru construcția veche și terenul neconstruibil,
// regimul propus pe factura FV-MF.

describe('clasificarea imobilului pentru TVA', () => {
  it('trimite opțiunea numai pentru construcția veche și terenul neconstruibil', () => {
    expect([1, 2, 3, 4, null].map(optionAllowed)).toEqual([false, false, true, true, false]);
    expect(propertyVatBody({ id: 5, rowVersion: 'AA==' }, 1, true)).toEqual({ id: 5, propertyVatClass: 1, propertyVatOption: false, rowVersion: 'AA==' });
    expect(propertyVatBody({ id: 5, rowVersion: 'AA==' }, 4, true).propertyVatOption).toBe(true);
  });

  it('arată regimul propus pe linia facturii', () => {
    expect(propertyVatRegimeKey('TAXABLE_BY_LAW')).toBe('sales.inv.asset.vat.byLaw');
    expect(propertyVatRegimeKey('EXEMPT_292')).toBe('sales.inv.asset.vat.exempt');
    expect(propertyVatRegimeKey('TAXABLE_BY_OPTION')).toBe('sales.inv.asset.vat.byOption');
    expect(propertyVatRegimeKey('X')).toBe('sales.inv.asset.vat.unknown');
  });
});
