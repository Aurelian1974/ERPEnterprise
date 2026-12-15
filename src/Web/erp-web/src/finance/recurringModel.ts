import { fromCents, toCents } from './entryModel';

/** Periodicitățile șabloanelor de note recurente (C2 3.8): luni între două note. */
export const periodicities = [1, 3, 6, 12] as const;

export type LineKind = 'fixed' | 'balance';

/** O linie a șablonului în formular: sumă fixă sau fracție Numărător/Numitor din soldul absolut al unui cont. */
export interface RecurringRow {
  readonly key: number;
  readonly accountCode: string;
  readonly side: number;
  readonly kind: LineKind;
  readonly amountRon: string;
  readonly balanceAccountCode: string;
  readonly numerator: string;
  readonly denominator: string;
  readonly costCenterId: number | undefined;
  readonly description: string;
}

export interface RecurringLinePayload {
  readonly accountId: number;
  readonly side: number;
  readonly amountRon: string | null;
  readonly balanceAccountId: number | null;
  readonly numerator: number | null;
  readonly denominator: number | null;
  readonly costCenterId: number | null;
  readonly description: string | null;
}

export type LineProblem = 'account' | 'amount' | 'balanceAccount' | 'fraction';

const wholeNumber = (value: string): number | undefined => (/^[1-9][0-9]{0,5}$/.test(value.trim()) ? Number(value.trim()) : undefined);

/** Fracția afișată într-o listă, de exemplu „1/12”. */
export const fractionText = (numerator: number | null, denominator: number | null): string =>
  numerator === null || denominator === null ? '' : `${numerator}/${denominator}`;

/**
 * Liniile trimise la server și problemele găsite (contul necunoscut, suma fixă lipsă, contul din sold necunoscut, fracția care nu e între 0 și 1).
 * Serverul repetă verificările; aici apar pe loc, înainte de salvare. Echilibrul se verifică numai fără linii din sold (cu ele, nota se echilibrează la generare).
 */
export function recurringLines(
  rows: readonly RecurringRow[],
  accountId: (code: string) => number | undefined,
): { readonly lines: readonly RecurringLinePayload[]; readonly problems: readonly { readonly key: number; readonly problem: LineProblem }[] } {
  const lines: RecurringLinePayload[] = [];
  const problems: { readonly key: number; readonly problem: LineProblem }[] = [];
  for (const r of rows) {
    const account = accountId(r.accountCode.trim());
    if (account === undefined) {
      problems.push({ key: r.key, problem: 'account' });
      continue;
    }
    const description = r.description.trim() === '' ? null : r.description.trim();
    if (r.kind === 'fixed') {
      const cents = toCents(r.amountRon);
      if (cents === null || cents === 0) {
        problems.push({ key: r.key, problem: 'amount' });
        continue;
      }
      lines.push({
        accountId: account,
        side: r.side,
        amountRon: fromCents(cents),
        balanceAccountId: null,
        numerator: null,
        denominator: null,
        costCenterId: r.costCenterId ?? null,
        description,
      });
      continue;
    }
    const balanceAccount = accountId(r.balanceAccountCode.trim());
    const numerator = wholeNumber(r.numerator);
    const denominator = wholeNumber(r.denominator);
    if (balanceAccount === undefined) {
      problems.push({ key: r.key, problem: 'balanceAccount' });
    } else if (numerator === undefined || denominator === undefined || numerator > denominator) {
      problems.push({ key: r.key, problem: 'fraction' });
    } else {
      lines.push({
        accountId: account,
        side: r.side,
        amountRon: null,
        balanceAccountId: balanceAccount,
        numerator,
        denominator,
        costCenterId: r.costCenterId ?? null,
        description,
      });
    }
  }
  return { lines, problems };
}

/** Șablonul fără linii din sold trebuie să fie echilibrat; cu linii din sold, echilibrul se vede la ciorna generată. */
export function isBalanced(rows: readonly RecurringRow[]): boolean {
  if (rows.some((r) => r.kind === 'balance')) {
    return true;
  }
  let difference = 0;
  for (const r of rows) {
    const cents = toCents(r.amountRon) ?? 0;
    difference += r.side === 1 ? cents : -cents;
  }
  return difference === 0;
}
