import { useQuery } from '@tanstack/react-query';
import { api } from './client';
import type { components } from './schema';
import { browser } from '../app/browser';
import { companyStore } from '../app/company';
import { watchWrites } from './pendingWrites';
import { unwrap } from './problem';

export type CurrentUser = components['schemas']['CurrentUserDto'];

/** Utilizatorul curent: permisiuni, module active, starea licentei, firmele si firma curenta (antetul si meniul, UI-07). */
export function useCurrentUser() {
  return useQuery({
    queryKey: ['core', 'me'],
    queryFn: async ({ client, queryKey, signal }): Promise<CurrentUser> => {
      const user = unwrap(await api.GET('/api/core/me', { signal }));
      const company = user.companyId > 0 ? user.companyId : undefined;
      const requested = companyStore.get();
      if (requested !== undefined && company !== requested) {
        // Utilizatorul nu mai are rol pe firma paginii: aplicatia se reincarca fara ea, iar serverul alege alta. Raspunsul nu ajunge pe
        // ecran, care ramane al firmei vechi pana la reincarcare.
        // Salvarile de pe drum se termina intai. Refuzul uneia nu mai opreste reincarcarea: fara rol pe firma, ea nu se mai poate relua.
        await watchWrites()();
        companyStore.rememberForReload(company);
        browser.reload();
        // Daca utilizatorul anuleaza plecarea (modificari nesalvate), ramane cu datele dinainte; la prima incarcare nu e nimic de aratat.
        return client.getQueryData<CurrentUser>(queryKey) ?? new Promise<never>(() => undefined);
      }
      companyStore.set(company);
      return user;
    },
    staleTime: 5 * 60_000,
    retry: false,
  });
}
