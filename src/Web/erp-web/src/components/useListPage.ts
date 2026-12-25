import { useState } from 'react';

/** Pagina cerută dintr-o listă pe care serverul o dă pe pagini. */
export interface ListPage {
  readonly page: number;
  readonly setPage: (page: number) => void;
}

/** Ce contează din răspunsul interogării (TanStack Query, cu `keepPreviousData`) pentru pagină și pentru textul de listă goală. */
interface ListAnswer {
  readonly data: { readonly total: number } | undefined;
  readonly isFetching: boolean;
  readonly isPlaceholderData: boolean;
}

/** Pagina unei liste filtrate: orice schimbare a filtrului începe de la prima pagină, și la revenirea la un filtru folosit înainte. */
export function useListPage(filterKey: string): ListPage {
  const [paging, setPaging] = useState({ key: filterKey, page: 1 });
  const changed = paging.key !== filterKey;
  // Pagina veche se uită chiar în randarea în care apare filtrul nou, deci nu ajunge nici în cerere, nici pe ecran.
  if (changed) setPaging({ key: filterKey, page: 1 });
  return { page: changed ? 1 : paging.page, setPage: (page) => setPaging({ key: filterKey, page }) };
}

/**
 * Se cheamă la randare, după interogare. Întoarce `true` când filtrul ales nu are nicio înregistrare; o spune numai răspunsul lui, nu datele filtrului
 * dinainte, păstrate pe ecran până răspunde serverul (UI-12).
 *
 * Pagina cerută poate ajunge dincolo de capăt, când înregistrările ies din filtru între două citiri: se revine la ultima care există. Hotărăște numai un
 * răspuns proaspăt: cel vechi, rămas în memorie, ar trimite înapoi și de pe o pagină care are din nou rânduri.
 */
export function settleList(list: ListAnswer, { page, setPage }: ListPage, pageSize: number): boolean {
  const total = list.data?.total;
  if (total !== undefined && !list.isFetching) {
    const last = Math.max(1, Math.ceil(total / pageSize));
    if (page > last) setPage(last);
  }
  return total === 0 && !list.isPlaceholderData;
}
