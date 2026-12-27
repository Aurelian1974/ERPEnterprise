import { useQueryClient, type QueryKey } from '@tanstack/react-query';
import { isRefusal } from '../api/problem';

/**
 * O scriere al cărei refuz spune de obicei că altcineva a lucrat între timp pe aceeași înregistrare: datele ei (`queryKeys`) se
 * recitesc, ca ecranul să arate starea de acum, iar a doua încercare să plece de la ea.
 *
 * Fără răspuns de la server, recitirea se reîncearcă de câteva ori și eroarea nu o așteaptă: datele pot sosi după ce utilizatorul a scris din
 * nou. De aceea formularul de peste ele ține ce s-a scris (`useMergedDraft`, `useMergedForm`), nu se reface la fiecare versiune.
 */
export function useRereadOnRefusal(...queryKeys: readonly QueryKey[]) {
  const queryClient = useQueryClient();
  return async <R>(write: () => Promise<R>): Promise<R> => {
    try {
      return await write();
    } catch (e) {
      const reread = Promise.all(queryKeys.map((queryKey) => queryClient.invalidateQueries({ queryKey })));
      if (isRefusal(e)) {
        await reread;
      }
      throw e;
    }
  };
}
