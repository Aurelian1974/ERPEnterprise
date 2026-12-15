import { describe, expect, it } from 'vitest';
import {
  CreditApproval,
  ReturnStatus,
  creditActions,
  creditOriginals,
  policyErrors,
  priceDifferenceError,
  priceDifferenceNet,
  returnActions,
  returnLineErrors,
  returnSettingsErrors,
} from './returnsApi';

// Vanzari V6.2: regulile ecranelor de retur si de note de credit (v6-01…v6-08).
describe('returul de la client', () => {
  it('se primeste din ciorna sau autorizat, asteapta deciziile cand e receptionat si nota cand e verificat', () => {
    expect(returnActions({ status: ReturnStatus.draft, creditNoteId: null }, [{ creditQty: '12' }])).toEqual({
      approve: true,
      receive: true,
      cancel: true,
      decide: false,
      credit: false,
    });
    expect(returnActions({ status: ReturnStatus.approved, creditNoteId: null }, [])).toMatchObject({ approve: false, receive: true, cancel: true });
    expect(returnActions({ status: ReturnStatus.received, creditNoteId: null }, [{ creditQty: '12' }])).toMatchObject({
      receive: false,
      decide: true,
      credit: false,
    });
    expect(returnActions({ status: ReturnStatus.verified, creditNoteId: null }, [{ creditQty: '12' }]).credit).toBe(true);
  });

  it('nu propune nota de credit pentru marfa nefacturata sau cand nota exista deja (V6-A9)', () => {
    expect(returnActions({ status: ReturnStatus.verified, creditNoteId: null }, [{ creditQty: '0' }]).credit).toBe(false);
    expect(returnActions({ status: ReturnStatus.verified, creditNoteId: 7 }, [{ creditQty: '12' }]).credit).toBe(false);
    expect(returnActions({ status: ReturnStatus.closed, creditNoteId: null }, [{ creditQty: '12' }])).toEqual({
      approve: false,
      receive: false,
      cancel: false,
      decide: false,
      credit: false,
    });
  });

  it('cere macar o linie si cantitati in restul de returnat (V1-A7)', () => {
    expect(returnLineErrors([{ lineId: 1, qty: '', max: 100 }])).toEqual({ none: true, bad: [] });
    expect(
      returnLineErrors([
        { lineId: 1, qty: '12', max: 100 },
        { lineId: 2, qty: '', max: 5 },
      ]),
    ).toEqual({ none: false, bad: [] });
    expect(
      returnLineErrors([
        { lineId: 1, qty: '101', max: 100 },
        { lineId: 2, qty: '0', max: 5 },
        { lineId: 3, qty: 'x', max: 5 },
      ]).bad,
    ).toEqual([1, 2, 3]);
    expect(returnLineErrors([{ lineId: 1, qty: '2,5', max: 2.5 }]).bad).toEqual([]);
  });
});

describe('nota de credit', () => {
  it('factura validata se storneaza, cea stornata se refactureaza, nota nu se storneaza', () => {
    expect(creditActions({ status: 3 })).toMatchObject({ reverse: true, priceDifference: true, reinvoice: false, submit: false, decide: false });
    expect(creditActions({ status: 8 })).toMatchObject({ reverse: false, reinvoice: true });
    expect(creditActions({ status: 3, isReversal: true })).toMatchObject({ reverse: false, priceDifference: false, reinvoice: false });
    expect(creditActions({ status: 1 })).toMatchObject({ reverse: false, submit: false });
  });

  it('ciorna notei se trimite la aprobare, iar cea in asteptare se aproba sau se respinge (V6-A8)', () => {
    expect(creditActions({ status: 1, isReversal: true, approvalStatus: null })).toMatchObject({ submit: true, decide: false });
    expect(creditActions({ status: 1, isReversal: true, approvalStatus: CreditApproval.pending })).toMatchObject({ submit: false, decide: true });
    expect(creditActions({ status: 1, isReversal: true, approvalStatus: CreditApproval.rejected })).toMatchObject({ submit: true, decide: false });
    expect(creditActions({ status: 1, isReversal: true, approvalStatus: CreditApproval.approved })).toMatchObject({ submit: false, decide: false });
  });

  it('diferenta de pret e pozitiva si sub pretul facturat; valoarea e cantitatea ori diferenta (V6-A6)', () => {
    expect(priceDifferenceError('', 1.5)).toBe(false);
    expect(priceDifferenceError('0,10', 1.5)).toBe(false);
    expect(priceDifferenceError('0', 1.5)).toBe(true);
    expect(priceDifferenceError('1,5', 1.5)).toBe(true);
    expect(priceDifferenceError('abc', 1.5)).toBe(true);
    expect(
      priceDifferenceNet([
        { qty: 600, difference: '0,10' },
        { qty: 10, difference: '' },
      ]),
    ).toBe(60);
  });
});

describe('configurarea retururilor', () => {
  it('valideaza politica de retur', () => {
    const ok = { code: 'HORECA', name: 'HoReCa standard', maxDays: '30', approvalValidDays: '14', restockingFeePct: '0' };
    expect(Object.values(policyErrors(ok)).some(Boolean)).toBe(false);
    expect(policyErrors({ ...ok, code: ' ', maxDays: '0', approvalValidDays: '400', restockingFeePct: '101' })).toEqual({
      code: true,
      name: false,
      maxDays: true,
      approvalValidDays: true,
      restockingFeePct: true,
    });
  });

  it('valideaza fereastra SGR si ziua deconturilor', () => {
    expect(returnSettingsErrors({ sgrDays: '365', rebateDay: '3' })).toEqual({ sgrDays: false, rebateDay: false });
    expect(returnSettingsErrors({ sgrDays: '0', rebateDay: '29' })).toEqual({ sgrDays: true, rebateDay: true });
  });
});

describe('facturile initiale ale notei de credit', () => {
  it('vin din antet la storno si de pe linii la diferenta de pret, fara dubluri', () => {
    expect(
      creditOriginals({ header: { reversedInvoiceId: 7, reversedInvoiceNumber: 'FV 7' }, lines: [{ originalInvoiceId: 7, originalInvoiceNumber: 'FV 7' }] }),
    ).toEqual([{ id: 7, number: 'FV 7' }]);
    expect(
      creditOriginals({ header: {}, lines: [{ originalInvoiceId: 3, originalInvoiceNumber: 'FV 3' }, { originalInvoiceId: 3 }, { originalInvoiceId: 4 }, {}] }),
    ).toEqual([
      { id: 3, number: 'FV 3' },
      { id: 4, number: null },
    ]);
  });
});
