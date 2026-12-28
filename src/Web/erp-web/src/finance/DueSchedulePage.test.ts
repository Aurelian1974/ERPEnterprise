import { describe, expect, it } from 'vitest';
import { addDays, calendarWeeks, dayLabel, notes, payable } from './DueSchedulePage';

describe('due schedule helpers', () => {
  it('labels days and adds days without time zones', () => {
    expect(dayLabel('2026-11-16')).toBe('Lu 16.11');
    expect(dayLabel('2026-11-22')).toBe('Du 22.11');
    expect(addDays('2026-11-23', 13)).toBe('2026-12-06');
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01');
  });

  it('lists the observations and refuses blocked or disputed invoices for payment orders', () => {
    const base = {
      anafInactive: false,
      eInvoiceStatus: 4,
      spvExempt: false,
      isDisputed: false,
      isBlockedForPayment: false,
      partnerBlocked: false,
      partnerBankAccountId: 3,
      isOnDraftOrder: false,
    };
    expect(notes(base)).toEqual([]);
    expect(notes({ ...base, anafInactive: true, eInvoiceStatus: 5 })).toEqual(['due.note.anaf', 'settle.einv.missing']);
    expect(notes({ ...base, eInvoiceStatus: 5, spvExempt: true, partnerBankAccountId: null })).toEqual(['due.note.noAccount']);
    expect(payable(base)).toBe(true);
    expect(payable({ ...base, partnerBlocked: true })).toBe(false);
    expect(payable({ ...base, isOnDraftOrder: true })).toBe(false);
    expect(notes({ ...base, isOnDraftOrder: true })).toEqual(['due.note.onDraftOrder']);
  });
});

describe('calendarWeeks', () => {
  const day = (d: string) => ({ day: d, receivableCount: 1, receivableRon: '10.00', payableCount: 0, payableRon: '0.00' });

  it('porneste saptamana de luni si marcheaza zilele din afara intervalului', () => {
    // 2026-12-09 este miercuri: prima saptamana incepe luni 07.12 si zilele 07–08 sunt in afara intervalului.
    const weeks = calendarWeeks('2026-12-09', '2026-12-22', [day('2026-12-09'), day('2026-12-22')]);
    expect(weeks).toHaveLength(3);
    expect(weeks[0]?.[0]?.date).toBe('2026-12-07');
    expect(weeks[0]?.[0]?.inRange).toBe(false);
    expect(weeks[0]?.[2]?.inRange).toBe(true);
    expect(weeks[0]?.[2]?.data?.day).toBe('2026-12-09');
    expect(weeks[2]?.[1]?.date).toBe('2026-12-22');
    expect(weeks[2]?.[1]?.data?.day).toBe('2026-12-22');
  });

  it('ignora restantele (zi null) si nu produce o saptamana in plus cand intervalul se termina duminica', () => {
    const weeks = calendarWeeks('2026-12-07', '2026-12-13', [{ day: null, receivableCount: 2, receivableRon: '5.00', payableCount: 0, payableRon: '0.00' }]);
    expect(weeks).toHaveLength(1);
    expect(weeks[0]?.every((c) => c.inRange && c.data === null)).toBe(true);
  });
});
