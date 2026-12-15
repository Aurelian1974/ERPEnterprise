import type { components } from '../api/schema';
import type { TextKey } from '../i18n';

export type ProposalDetail = components['schemas']['ProposalDto'];
export type ProposalItem = components['schemas']['ProposalItemDto'];
export type ProposalLine = components['schemas']['ProposalLineDto'];

/** Starile propunerii (F5 3.1): 1 ciorna, 2 in aprobare, 3 aprobata, 4 generata, 5 respinsa. */
export const ProposalStatusValue = { draft: 1, inApproval: 2, approved: 3, generated: 4, rejected: 5 } as const;

/** Decizia unui aprobator (F5 3.2): 1 aproba, 2 returneaza la ciorna, 3 respinge integral. */
export const DecisionValue = { approve: 1, returned: 2, reject: 3 } as const;

/** Starea liniei: 1 propusa, 2 respinsa, 3 generata, 4 sarita la generare. */
export const LineStatusValue = { proposed: 1, rejected: 2, generated: 3, skipped: 4 } as const;

export const proposalKeys = { all: ['finance', 'payment-proposals'] as const };

export const statusLabels: Readonly<Record<number, TextKey>> = {
  1: 'pp.status.draft',
  2: 'pp.status.inApproval',
  3: 'pp.status.approved',
  4: 'pp.status.generated',
  5: 'pp.status.rejected',
};

export const statusPills: Readonly<Record<number, string>> = { 1: 'pill', 2: 'pill warn', 3: 'pill ok', 4: 'pill ok', 5: 'pill bad' };

/** Suma ca numar intreg de subunitati (fara `number`: sumele raman siruri, calculul foloseste BigInt). Intoarce 0n pentru un sir gol sau invalid. */
export function toCents(value: string | null | undefined): bigint {
  if (value == null || !/^-?\d+(\.\d+)?$/.test(value.trim())) return 0n;
  const negative = value.trim().startsWith('-');
  const [whole = '0', fraction = ''] = value.trim().replace('-', '').split('.');
  const cents = BigInt(whole) * 100n + BigInt((fraction + '00').slice(0, 2));
  return negative ? -cents : cents;
}

/** Subunitatile inapoi in text cu doua zecimale („1234.56”). */
export function fromCents(cents: bigint): string {
  const negative = cents < 0n;
  const abs = negative ? -cents : cents;
  const text = `${(abs / 100n).toString()}.${(abs % 100n).toString().padStart(2, '0')}`;
  return negative ? `-${text}` : text;
}

export interface AccountTotal {
  readonly accountCode: string;
  readonly currencyCode: string;
  readonly total: string;
}

/** Totalul propus pe contul de trezorerie si moneda contului, doar pentru liniile incluse („Pe conturi, dupa plata”). */
export function totalsByAccount(lines: readonly ProposalLine[], includedIds?: ReadonlySet<number>): AccountTotal[] {
  const sums = new Map<string, { accountCode: string; currencyCode: string; cents: bigint }>();
  for (const line of lines) {
    const counted =
      includedIds === undefined ? line.lineStatus === LineStatusValue.proposed || line.lineStatus === LineStatusValue.generated : includedIds.has(line.id);
    if (!counted) continue;
    const key = `${line.treasuryAccountCode}|${line.treasuryCurrencyCode}`;
    const current = sums.get(key) ?? { accountCode: line.treasuryAccountCode, currencyCode: line.treasuryCurrencyCode, cents: 0n };
    current.cents += toCents(line.proposedAmount);
    sums.set(key, current);
  }

  return [...sums.values()].map((s) => ({ accountCode: s.accountCode, currencyCode: s.currencyCode, total: fromCents(s.cents) }));
}

/** Liniile grupate pe furnizor, in ordinea primei aparitii. */
export function groupByPartner(lines: readonly ProposalLine[]): { readonly partnerName: string; readonly lines: ProposalLine[] }[] {
  const groups = new Map<number, { partnerName: string; lines: ProposalLine[] }>();
  for (const line of lines) {
    const group = groups.get(line.partnerId) ?? { partnerName: line.partnerName, lines: [] };
    group.lines.push(line);
    groups.set(line.partnerId, group);
  }

  return [...groups.values()];
}

/** „Aprobare 1/2”: nivelul atins din nivelurile cerute, pentru o propunere in aprobare. */
export function approvalProgress(item: Pick<ProposalItem, 'currentApprovalLevel' | 'requiredApprovalLevel'>): string {
  return `${String(item.currentApprovalLevel)}/${String(item.requiredApprovalLevel ?? 1)}`;
}
