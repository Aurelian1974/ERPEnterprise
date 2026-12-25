import { keepPreviousData } from '@tanstack/react-query';
import { useState } from 'react';

/** Pagina cerută dintr-o listă pe care serverul o dă pe pagini. */
export interface ListPage {
  readonly page: number;
  readonly setPage: (page: number) => void;
}

/** Ce contează din răspunsul interogării (cu `pagedQuery`) pentru pagină și pentru textul de listă goală. */
interface ListAnswer {
  readonly data: { readonly total: number } | undefined;
  readonly isPlaceholderData: boolean;
}

/**
 * Opțiunile comune ale interogării unei liste paginate. Rândurile dinainte rămân pe ecran până răspunde serverul (UI-12), iar o pagină de după prima se
 * uită când e părăsită: golită între timp, s-ar redeschide altfel cu răspunsul ei vechi, fără rânduri și cu „51–50 din 50”.
 */
export function pagedQuery(page: number) {
  return { placeholderData: keepPreviousData, ...(page > 1 ? { gcTime: 0 } : {}) };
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
 * Se cheamă la randare, după interogare. Întoarce `true` când filtrul ales nu are nicio înregistrare. Pagina cerută poate ajunge dincolo de capăt, când
 * înregistrările ies din filtru între două citiri: se revine la ultima care există. Hotărăște numai răspunsul filtrului și al paginii alese, nu
 * rândurile dinainte, păstrate pe ecran până vine el.
 */
export function settleList(list: ListAnswer, { page, setPage }: ListPage, pageSize: number): boolean {
  if (list.data === undefined || list.isPlaceholderData) return false;
  const last = Math.max(1, Math.ceil(list.data.total / pageSize));
  if (page > last) setPage(last);
  return list.data.total === 0;
}
