import { addDecimals, compareDecimals, isDecimalText } from '../format/money';

/**
 * Impartirea soldului unui cont pe analitice, citita o singura data din textul tastat: aceleasi procente intra in total si in cerere. „50.” se citeste 50, ca
 * pe server; un text gresit nu intra in total si blocheaza impartirea.
 */
export function splitPlan(accountIds: readonly number[], percents: Readonly<Record<number, string>>) {
  const entered = accountIds
    .map((accountId) => ({ accountId, percent: (percents[accountId] ?? '').trim().replace(/^(\d+)\.$/, '$1') }))
    .filter((x) => x.percent !== '');
  const valid = entered.filter((x) => isDecimalText(x.percent) && compareDecimals(x.percent) >= 0);
  const total = addDecimals(...valid.map((x) => x.percent));
  return {
    total,
    complete: valid.length === entered.length && compareDecimals(total, '100') === 0,
    invalid: entered.filter((x) => !valid.includes(x)).map((x) => x.accountId),
    targets: valid.filter((x) => compareDecimals(x.percent) > 0),
  };
}
