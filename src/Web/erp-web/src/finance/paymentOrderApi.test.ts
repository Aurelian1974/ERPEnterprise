import { describe, expect, it } from 'vitest';
import { awaitsApproval, type PaymentOrderItem } from './paymentOrderApi';

const order = (id: number, status: number, confirmationStatus: number | null, isApproved = false, origin = 1, reversalOfId: number | null = null) =>
  ({ id, status, confirmationStatus, isApproved, origin, reversalOfId }) as PaymentOrderItem;

describe('paymentOrderApi', () => {
  it('awaits approval only for validated, unconfirmed, unapproved orders that are not from the statement', () => {
    expect(awaitsApproval(order(1, 2, 1))).toBe(true);
    expect(awaitsApproval(order(2, 2, 1, true))).toBe(false);
    expect(awaitsApproval(order(3, 2, 2))).toBe(false);
    expect(awaitsApproval(order(4, 2, 1, false, 2))).toBe(false);
    expect(awaitsApproval(order(5, 2, null, false, 1, 9))).toBe(false);
    expect(awaitsApproval(order(6, 1, null))).toBe(false);
  });
});
