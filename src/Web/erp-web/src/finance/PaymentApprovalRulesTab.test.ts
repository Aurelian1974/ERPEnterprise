import { describe, expect, it } from 'vitest';
import { renumber, thresholdsAscend } from './PaymentApprovalRulesTab';

const rule = (level: number, thresholdRon: string) => ({ level, thresholdRon, basis: 1, approverRoleId: 1 });

describe('regulile de aprobare a plăților', () => {
  it('renumerotează nivelurile după ștergere', () => {
    expect(renumber([rule(5, '0'), rule(9, '100')]).map((r) => r.level)).toEqual([1, 2]);
  });
  it('cere praguri crescătoare', () => {
    expect(thresholdsAscend([rule(1, '0'), rule(2, '5000.00')])).toBe(true);
    expect(thresholdsAscend([rule(1, '5000'), rule(2, '100')])).toBe(false);
  });
});
