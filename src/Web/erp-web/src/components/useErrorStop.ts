import { useCallback } from 'react';
import { refuseAmbiguousNumbers } from './ambiguousFields';
import { useNotifier } from './Notifier';

/**
 * Oprirea unui formular care își verifică singur câmpurile înaintea scrierii: `if (stopped(hasErrors(errors))) return;`. El nu ajunge la
 * `useExclusive`, deci un număr ambiguu („1.500”) ar rămâne numai cu marcajul roșu: aici câmpul primește focusul și mesajul cu ambele scrieri (R239).
 * Căutarea e după desenare, fiindcă ecranul poate deschide abia acum tabul cu greșeala.
 */
export function useErrorStop() {
  const { notify } = useNotifier();
  return useCallback(
    (hasErrors: boolean): boolean => {
      if (hasErrors) {
        setTimeout(() => refuseAmbiguousNumbers(notify), 0);
      }
      return hasErrors;
    },
    [notify],
  );
}
