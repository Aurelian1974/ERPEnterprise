import { useCallback } from 'react';
import { refuseAmbiguousNumbers } from './ambiguousFields';
import { t } from '../i18n';
import { useNotifier } from './Notifier';
import { unsavedChanges, type DiscardScope } from './UnsavedChanges';

/** Raza gărzii pentru ce e scris într-un panou ajutător al documentului (grila de variante) și încă neadăugat pe linii. */
export const PENDING_ENTRY: DiscardScope = 'card:pending-entry';

/**
 * Oprirea unui formular care își verifică singur câmpurile înaintea scrierii: `if (stopped(hasErrors(errors))) return;`. El nu ajunge la
 * `useExclusive`, deci un număr ambiguu („1.500”) ar rămâne numai cu marcajul roșu: aici câmpul primește focusul și mesajul cu ambele scrieri (R239).
 * Căutarea e după desenare, fiindcă ecranul poate deschide abia acum tabul cu greșeala.
 *
 * Se oprește și cât un panou are cantități neadăugate (`PENDING_ENTRY`): documentul s-ar salva fără ele, iar plecarea spre el le-ar pierde.
 */
export function useErrorStop() {
  const { notify } = useNotifier();
  return useCallback(
    (hasErrors: boolean): boolean => {
      if (hasErrors) {
        setTimeout(() => refuseAmbiguousNumbers(notify), 0);
      }
      if (!unsavedChanges.wouldAsk(PENDING_ENTRY)) {
        return hasErrors;
      }
      notify(t('unsaved.pendingEntry'), 'error');
      return true;
    },
    [notify],
  );
}
