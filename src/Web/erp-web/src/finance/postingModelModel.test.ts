import { describe, expect, it } from 'vitest';
import { cleanLines, linesProblem, newLine, optional, startingLines, todayIso } from './postingModelModel';

describe('liniile unei variante noi (C2 3.2)', () => {
  it('pornesc de la varianta aleasa sau de la o pereche debit / credit', () => {
    expect(startingLines(undefined).map((l) => l.side)).toEqual([1, 2]);
    const from = [{ ...newLine(1), accountKey: 'Treasury' }, { ...newLine(2), accountKey: 'TreasuryCounter' }];
    const copy = startingLines(from);
    expect(copy.map((l) => l.accountKey)).toEqual(['Treasury', 'TreasuryCounter']);
    expect(copy[0]).not.toBe(from[0]);
  });

  it('cer debit si credit, componenta, cheia si contul implicit la cheia Fixed', () => {
    expect(linesProblem([])).toBe('models.problem.noLines');
    expect(linesProblem([{ ...newLine(1), component: ' ' }, newLine(2)])).toBe('models.problem.incomplete');
    expect(linesProblem([newLine(1), newLine(2)])).toBe('models.problem.fixedAccount');
    expect(linesProblem([{ ...newLine(1), defaultAccountCode: '5311' }, { ...newLine(1), defaultAccountCode: '4111' }])).toBe('models.problem.oneSide');
    // Chitanta: 5311 = 4111 (casa pe cheia Treasury, clientul pe PartnerReceivable).
    expect(linesProblem([{ ...newLine(1), accountKey: 'Treasury' }, { ...newLine(2), accountKey: 'PartnerReceivable', defaultAccountCode: '4111' }])).toBeUndefined();
  });

  it('se curata inainte de trimitere', () => {
    expect(cleanLines([{ ...newLine(1), component: ' Amount ', defaultAccountCode: ' ' }])[0]).toMatchObject({ component: 'Amount', defaultAccountCode: null });
    expect(optional('  ')).toBeNull();
    expect(optional(' Finance.Receipt ')).toBe('Finance.Receipt');
    expect(todayIso(new Date(2026, 10, 9))).toBe('2026-11-09');
  });
});
