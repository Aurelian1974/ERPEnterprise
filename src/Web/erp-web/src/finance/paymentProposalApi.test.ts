import { describe, expect, it } from 'vitest';
import { approvalProgress, fromCents, groupByPartner, toCents, totalsByAccount, type ProposalLine } from './paymentProposalApi';

const line = (id: number, partnerId: number, amount: string, status = 1, account = 'BCR-RON', currency = 'RON'): ProposalLine => ({
  id,
  lineNumber: id,
  openItemId: id,
  documentNo: `FF ${String(id)}`,
  partnerId,
  partnerName: `Furnizor ${String(partnerId)}`,
  dueDate: '2026-11-19',
  currencyCode: 'RON',
  openAmount: amount,
  proposedAmount: amount,
  proposedAmountRon: amount,
  treasuryAccountId: 1,
  treasuryAccountCode: account,
  treasuryCurrencyCode: currency,
  priority: 3,
  warnings: [],
  lineStatus: status as ProposalLine['lineStatus'],
  rejectReason: null,
  paymentOrderId: null,
  paymentOrderNumber: null,
});

describe('propuneri de plată', () => {
  it('sumele se adună în subunități, fără erori de virgulă mobilă', () => {
    expect(fromCents(toCents('0.10') + toCents('0.20'))).toBe('0.30');
    expect(fromCents(toCents('18450.00') + toCents('22600.5'))).toBe('41050.50');
    expect(toCents('abc')).toBe(0n);
    expect(fromCents(toCents('-5.07'))).toBe('-5.07');
  });

  it('totalul pe cont numără doar liniile propuse sau generate', () => {
    const lines = [line(1, 1, '100.10'), line(2, 1, '50.05'), line(3, 2, '999.00', 2), line(4, 2, '7.00', 1, 'ING-EUR', 'EUR')];
    expect(totalsByAccount(lines)).toEqual([
      { accountCode: 'BCR-RON', currencyCode: 'RON', total: '150.15' },
      { accountCode: 'ING-EUR', currencyCode: 'EUR', total: '7.00' },
    ]);
  });

  it('o selecție explicită înlocuiește starea liniei', () => {
    const lines = [line(1, 1, '10.00'), line(2, 1, '5.00')];
    expect(totalsByAccount(lines, new Set([2]))).toEqual([{ accountCode: 'BCR-RON', currencyCode: 'RON', total: '5.00' }]);
  });

  it('liniile se grupează pe furnizor în ordinea apariției', () => {
    const groups = groupByPartner([line(1, 7, '1.00'), line(2, 3, '1.00'), line(3, 7, '1.00')]);
    expect(groups.map((g) => [g.partnerName, g.lines.length])).toEqual([
      ['Furnizor 7', 2],
      ['Furnizor 3', 1],
    ]);
  });

  it('progresul aprobării arată nivelul atins din cele cerute', () => {
    expect(approvalProgress({ currentApprovalLevel: 1, requiredApprovalLevel: 2 })).toBe('1/2');
    expect(approvalProgress({ currentApprovalLevel: 0, requiredApprovalLevel: null })).toBe('0/1');
  });
});
