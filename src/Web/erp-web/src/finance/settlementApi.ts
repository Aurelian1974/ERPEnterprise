import { absDecimal, compareDecimals, negateAmount, sumAmounts } from '../format/money';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { t, type TextKey } from '../i18n';
import { fromCents, toCents } from './paymentProposalApi';

export type PartnerBalanceList = components['schemas']['PartnerBalanceListDto'];
export type PartnerBalanceRow = components['schemas']['PartnerBalanceRowDto'];
export type PartnerBalance = components['schemas']['PartnerBalanceDto'];
export type OpenItem = components['schemas']['OpenItemListDto'];
export type PartnerAllocation = components['schemas']['PartnerAllocationDto'];
export type FinanceProfile = components['schemas']['PartnerFinanceProfileDto'];
export type DueItem = components['schemas']['DueItemDto'];

/** Rolul partenerului in decontari (F3 3.1). */
export const Role = { Customer: 1, Supplier: 2 } as const;

/** Tipul partidei (F3 3.1); aceleasi valori ca OpenItemKind pe server. */
export const Kind = {
  Invoice: 1,
  CreditNote: 2,
  AdvanceInvoice: 3,
  DebitNote: 4,
  Payment: 5,
  OpeningBalance: 6,
  Compensation: 7,
  CommercialPaper: 8,
  WriteOff: 9,
  EmployeePayment: 10,
} as const;

/** Filtrul listei de solduri (macheta f3-01). */
export type BalanceFilter = 'customers' | 'suppliers' | 'overdue' | 'unallocated' | 'both';

export interface BalanceQuery {
  readonly asOf: string;
  readonly filter: BalanceFilter;
  readonly search: string;
}

export const settlementKeys = {
  all: ['finance', 'settlement'] as const,
  balances: (q: BalanceQuery) => ['finance', 'settlement', 'balances', q] as const,
  partner: (id: number) => ['finance', 'settlement', 'partner', id] as const,
  /** Scadențarul: programul pe zile și facturile unei zile se recitesc împreună, fiindcă un ordin le schimbă pe amândouă. */
  due: ['finance', 'settlement', 'due'] as const,
  dueDays: (from: string, to: string) => ['finance', 'settlement', 'due', 'days', from, to] as const,
  dueItems: (role: number, day: string, overdue: boolean) => ['finance', 'settlement', 'due', 'items', role, day, overdue] as const,
};

/** Parametrii API ai filtrului: rolul si comutatoarele. */
export function balanceParams(q: BalanceQuery) {
  return {
    asOf: q.asOf,
    ...(q.search.trim() === '' ? {} : { search: q.search.trim() }),
    ...(q.filter === 'customers' || q.filter === 'overdue' ? { role: Role.Customer } : {}),
    ...(q.filter === 'suppliers' ? { role: Role.Supplier } : {}),
    ...(q.filter === 'overdue' ? { onlyOverdue: true } : {}),
    ...(q.filter === 'unallocated' ? { onlyUnallocated: true } : {}),
    ...(q.filter === 'both' ? { bothRoles: true } : {}),
  };
}

export function usePartnerBalances(q: BalanceQuery) {
  return useQuery({
    queryKey: settlementKeys.balances(q),
    queryFn: async () => unwrap(await api.GET('/api/finance/partner-balances', { params: { query: balanceParams(q) } })),
    placeholderData: keepPreviousData,
  });
}

export function usePartnerBalance(partnerId: number | undefined) {
  return useQuery({
    queryKey: [...settlementKeys.partner(partnerId ?? 0), 'balance'],
    queryFn: async () => unwrap(await api.GET('/api/finance/partners/{partnerId}/balance', { params: { path: { partnerId: partnerId ?? 0 } } })),
    enabled: partnerId !== undefined,
  });
}

export function useOpenItems(partnerId: number | undefined, onlyOpen = true, role?: number) {
  return useQuery({
    queryKey: [...settlementKeys.partner(partnerId ?? 0), 'items', onlyOpen, role ?? 0],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/finance/partners/{partnerId}/open-items', {
          params: { path: { partnerId: partnerId ?? 0 }, query: { onlyOpen, ...(role === undefined ? {} : { role }) } },
        }),
      ),
    enabled: partnerId !== undefined,
  });
}

export function usePartnerAllocations(partnerId: number | undefined, role?: number) {
  return useQuery({
    queryKey: [...settlementKeys.partner(partnerId ?? 0), 'allocations', role ?? 0],
    queryFn: async () =>
      unwrap(
        await api.GET('/api/finance/partners/{partnerId}/allocations', {
          params: { path: { partnerId: partnerId ?? 0 }, query: role === undefined ? {} : { role } },
        }),
      ),
    enabled: partnerId !== undefined,
  });
}

export function useFinanceProfile(partnerId: number, role: number, enabled = true) {
  return useQuery({
    queryKey: [...settlementKeys.partner(partnerId), 'profile', role],
    queryFn: async () => unwrap(await api.GET('/api/finance/partners/{partnerId}/finance-profile/{role}', { params: { path: { partnerId, role } } })),
    enabled,
  });
}

/** Intarzierea unei partide la o data, in zile (0 = in termen sau scadenta azi). */
export function overdueDays(dueDate: string, today: string): number {
  const days = Math.round((Date.parse(today) - Date.parse(dueDate)) / 86_400_000);
  return days > 0 ? days : 0;
}

const kindLabels: Readonly<Record<number, TextKey>> = {
  1: 'settle.kind.invoice',
  2: 'settle.kind.creditNote',
  3: 'settle.kind.advanceInvoice',
  4: 'settle.kind.debitNote',
  5: 'settle.kind.payment',
  6: 'settle.kind.opening',
  7: 'settle.kind.compensation',
  8: 'settle.kind.paper',
  9: 'settle.kind.writeOff',
  10: 'settle.kind.employeePayment',
};
export const kindLabel = (kind: number): TextKey => kindLabels[kind] ?? 'settle.kind.invoice';

const sourceLabels: Readonly<Record<number, TextKey>> = {
  1: 'settle.source.auto',
  2: 'settle.source.manual',
  3: 'settle.source.compensation',
  4: 'settle.source.reversal',
  5: 'settle.source.paper',
  6: 'settle.source.writeOff',
  7: 'settle.source.import',
};
export const allocationSourceLabel = (source: number): TextKey => sourceLabels[source] ?? 'settle.source.manual';

const eInvoiceLabels: Readonly<Record<number, TextKey | undefined>> = {
  1: 'settle.einv.sent',
  2: 'settle.einv.accepted',
  3: 'settle.einv.rejected',
  4: 'settle.einv.received',
  5: 'settle.einv.missing',
};
export const eInvoiceLabel = (status: number): TextKey | undefined => eInvoiceLabels[status];
const eInvoicePills: Readonly<Record<number, string>> = { 1: 'pill info', 2: 'pill ok', 3: 'pill bad', 4: 'pill ok', 5: 'pill warn' };
export const eInvoicePill = (status: number): string => eInvoicePills[status] ?? 'pill';

/** Partile vechimii pentru bara din lista de solduri: procente din soldul de sensul rolului (in termen, 1–30, 31–60, peste 60). */
export function agingShares(row: Pick<PartnerBalanceRow, 'currentRon' | 'days30Ron' | 'days60Ron' | 'over60Ron'>): number[] {
  const values = [row.currentRon, row.days30Ron, row.days60Ron, row.over60Ron].map((v) => toCents(absDecimal(v)));
  const total = values.reduce((a, b) => a + b, 0n);
  return total === 0n ? [0, 0, 0, 0] : values.map((v) => Number((v * 2000n + total) / (total * 2n)) / 10);
}

/** O partida aleasa in ecranul Alocare, cu suma de alocat (pozitiva, in moneda partidei). */
export interface AllocationPick {
  readonly id: number;
  readonly amount: string;
}

/**
 * Perechile de alocare din partidele alese (F3 4.3): debitele si creditele se potrivesc in ordinea data (doi indici), fiecare pereche cu
 * minimul dintre ce mai e de alocat pe cele doua; ce depaseste pe o parte ramane nealocat.
 */
export function pairAllocations(
  debits: readonly AllocationPick[],
  credits: readonly AllocationPick[],
): { debitId: number; creditId: number; amount: string }[] {
  const pairs: { debitId: number; creditId: number; amount: string }[] = [];
  const d = debits.map((x) => ({ ...x, left: toCents(x.amount) }));
  const c = credits.map((x) => ({ ...x, left: toCents(x.amount) }));
  let i = 0;
  let j = 0;
  while (i < d.length && j < c.length) {
    const debit = d[i];
    const credit = c[j];
    if (debit === undefined || credit === undefined) break;
    const cents = debit.left < credit.left ? debit.left : credit.left;
    if (cents > 0n) pairs.push({ debitId: debit.id, creditId: credit.id, amount: fromCents(cents) });
    debit.left -= cents;
    credit.left -= cents;
    if (debit.left === 0n) i += 1;
    if (credit.left === 0n) j += 1;
  }
  return pairs;
}

/**
 * Propunerea FIFO (F3 4.3 pasul 3): toate creditele deschise (in ordinea lor) pe cele mai vechi debite, fara partidele in litigiu; intoarce
 * sumele propuse pe fiecare parte (doar cele cu suma > 0).
 */
export function proposeFifo(items: readonly OpenItem[]): { debits: Map<number, string>; credits: Map<number, string> } {
  const open = items.filter((i) => !i.isDisputed && i.currencyCode === (items[0]?.currencyCode ?? 'RON'));
  const debits = open.filter((i) => Number(i.openAmount) > 0).map((i) => ({ id: i.openItemId, amount: i.openAmount }));
  const credits = open.filter((i) => Number(i.openAmount) < 0).map((i) => ({ id: i.openItemId, amount: negateAmount(i.openAmount) }));
  const result = { debits: new Map<number, string>(), credits: new Map<number, string>() };
  for (const p of pairAllocations(debits, credits)) {
    result.debits.set(p.debitId, sumAmounts([result.debits.get(p.debitId), p.amount]));
    result.credits.set(p.creditId, sumAmounts([result.credits.get(p.creditId), p.amount]));
  }
  return result;
}

/** Propunerea unei plati (credit) stinse exact de o combinatie de facturi (debite). */
export interface CombinationProposal {
  readonly creditId: number;
  readonly debitIds: readonly number[];
}

/** Cel mult atatea facturi intr-o combinatie (F3 4.3 pasul 3) si atatea candidate se iau in calcul, cele mai vechi, ca numarul de combinatii sa ramana marginit. */
export const MAX_COMBINATION = 5;
export const MAX_COMBINATION_CANDIDATES = 40;

/**
 * Propuneri pe combinatii (F3 4.3 pasul 3): pentru fiecare credit deschis, cea mai scurta combinatie de cel mult 5 debite din aceeasi moneda a caror suma
 * este exact restul creditului; la aceeasi lungime se alege cea cu partidele cele mai vechi. O factura intra intr-o singura propunere, iar partidele in
 * litigiu se exclud. Calculul se face pe subunitati intregi si numai pe cele mai vechi 40 de debite.
 */
export function proposeCombinations(items: readonly OpenItem[]): CombinationProposal[] {
  const usable = items.filter((i) => !i.isDisputed);
  const debits = usable
    .filter((i) => toCents(i.openAmount) > 0n)
    .sort((a, b) => a.dueDate.localeCompare(b.dueDate) || a.openItemId - b.openItemId)
    .slice(0, MAX_COMBINATION_CANDIDATES)
    .map((i) => ({ id: i.openItemId, cents: toCents(i.openAmount), currency: i.currencyCode }));
  const credits = usable.filter((i) => toCents(i.openAmount) < 0n);
  const taken = new Set<number>();
  const result: CombinationProposal[] = [];
  for (const credit of credits) {
    const target = -toCents(credit.openAmount);
    const pool = debits.filter((d) => d.currency === credit.currencyCode && !taken.has(d.id));
    let found: number[] | undefined;
    const search = (start: number, left: bigint, chosen: number[], size: number): boolean => {
      if (left === 0n && chosen.length === size) {
        found = [...chosen];
        return true;
      }
      if (chosen.length === size) return false;
      for (let i = start; i < pool.length; i += 1) {
        const item = pool[i];
        if (item === undefined || item.cents > left) continue;
        chosen.push(item.id);
        if (search(i + 1, left - item.cents, chosen, size)) return true;
        chosen.pop();
      }
      return false;
    };
    for (let size = 1; size <= MAX_COMBINATION && found === undefined; size += 1) search(0, target, [], size);
    if (found !== undefined) {
      for (const id of found) taken.add(id);
      result.push({ creditId: credit.openItemId, debitIds: found });
    }
  }

  return result;
}

/**
 * Ce ramane pe fiecare partida aleasa dupa perechile de alocare (F3 4.3 pasul 4): restul absolut minus suma alocata pe ea; doar resturile
 * pozitive mai mici sau egale cu pragul ajustarii (diferente mici de ajustat, F3 3.6).
 */
export function smallRemainders(
  items: readonly OpenItem[],
  picked: readonly number[],
  pairs: readonly { debitId: number; creditId: number; amount: string }[],
  limit: string,
): { id: number; documentNo: string; amount: string }[] {
  return items
    .filter((i) => picked.includes(i.openItemId))
    .map((i) => {
      const allocated = sumAmounts(pairs.filter((p) => p.debitId === i.openItemId || p.creditId === i.openItemId).map((p) => p.amount));
      return { id: i.openItemId, documentNo: i.documentNo, amount: fromCents(toCents(absDecimal(i.openAmount)) - toCents(allocated)) };
    })
    .filter((r) => compareDecimals(r.amount) > 0 && compareDecimals(r.amount, limit) <= 0 && allocatedAny(pairs, r.id));
}

const allocatedAny = (pairs: readonly { debitId: number; creditId: number }[], id: number) => pairs.some((p) => p.debitId === id || p.creditId === id);

/**
 * Avertismentul din Alocare pentru furnizorul blocat la plată (F3 4.2, R205): întâi blocarea din profilul firmei, apoi cea la plăți (bitul 4)
 * de pe fișa partenerului, cu motivul. `undefined` = fără avertisment (alt rol sau neblocat). Motivul care se termină deja cu un semn de
 * sfârșit rămâne cum e, celorlalte li se adaugă punctul, ca în mesajul serverului. Serverul rămâne autoritatea.
 */
export function paymentBlockNotice(
  role: number,
  profile: Pick<FinanceProfile, 'isPaymentBlocked' | 'blockReason'> | undefined,
  block: { readonly blockedFor: number; readonly reason?: string | null } | undefined,
): string | undefined {
  if (role !== Role.Supplier) return undefined;
  const inCompany = profile?.isPaymentBlocked === true;
  if (!inCompany && (block === undefined || (block.blockedFor & 4) === 0)) return undefined;
  const reason = ((inCompany ? profile.blockReason : block?.reason) ?? '').trim();
  if (reason === '') return t('settle.alloc.blockedNoReason');
  return t('settle.alloc.blocked', { reason: /[.!?…]$/.test(reason) ? reason : `${reason}.` });
}

/**
 * Prima încercare a unei citiri s-a terminat, reușit sau eșuat. Rămâne adevărat la reîncărcări și cât se reîncearcă o citire eșuată, spre
 * deosebire de `isPending`, care redevine adevărat la orice reîncărcare a unei citiri fără date (UI-12).
 */
export function firstReadDone(query: { readonly isFetched: boolean; readonly failureCount: number }): boolean {
  return query.isFetched || query.failureCount > 0;
}
