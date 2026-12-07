import { describe, expect, it } from 'vitest';
import { isAppropriationAccount } from './ProfitAppropriationStep';

describe('isAppropriationAccount', () => {
  it('allows dividends, reserves and share capital, like the server (C3 3.6 step 6)', () => {
    expect(['457', '457.01', '1061', '1068', '1012'].every(isAppropriationAccount)).toBe(true);
  });

  it('refuses other accounts', () => {
    expect(['1171', '5121', '121', '4457'].some(isAppropriationAccount)).toBe(false);
  });
});
