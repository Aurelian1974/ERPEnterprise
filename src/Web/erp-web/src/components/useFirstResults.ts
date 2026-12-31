import { useQuery } from '@tanstack/react-query';

const ids = new WeakMap<object, number>();
let next = 0;

/** Un numar stabil pentru fiecare functie de cautare, ca sa poata intra in cheia interogarii. */
function searchId(search: object): number {
  let id = ids.get(search);
  if (id === undefined) {
    id = next++;
    ids.set(search, id);
  }
  return id;
}

const none: readonly never[] = [];

/**
 * Primele rezultate ale unei cautari pe server (cautarea fara text), aratate in lista inainte de orice tasta. Trec prin
 * TanStack Query (UI-03a): raman in cache intre afisari si se reimprospateaza la urmatoarea. `search` trebuie sa fie o
 * functie stabila (definita in afara componentei sau memorata); la esec lista ramane goala, iar motivul il spune
 * cadrul aplicatiei (`ReloadError`).
 */
export function useFirstResults<T>(search: (text: string) => Promise<T[]>): readonly T[] {
  return useFirstRead(search).data ?? none;
}

/** Citirea primelor rezultate, pentru campul care isi arata singur eroarea. */
export const useFirstRead = <T>(search: (text: string) => Promise<T[]>) =>
  useQuery({ queryKey: ['search-first', searchId(search)], queryFn: () => search(''), retry: false });
