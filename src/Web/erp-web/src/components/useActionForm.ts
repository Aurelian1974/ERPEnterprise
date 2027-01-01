import { useState } from 'react';
import { unsavedChanges, type AskScope, type DiscardScope } from './UnsavedChanges';

/** Raza gărzii unui formular de acțiune: alt formular de acțiune întreabă numai de el, nu și de ce e început în altă parte a fișei. */
export const ACTION_FORM: DiscardScope = 'card:action';

/**
 * Formularele de acțiune ale unei fișe (trimitere, anulare, confirmare): unul singur deschis odată, fiindcă salvarea lui schimbă starea
 * documentului, deci celelalte ar rămâne pe o acțiune care nu se mai poate face. Alt formular peste cel început întreabă (UI-18); același buton nu face
 * nimic, iar `close` („Anulează” sau acțiunea reușită) nu întreabă. Garda fiecărui formular deschis de aici are raza `ACTION_FORM`.
 */
export function useActionForm<T extends string>() {
  const [form, setForm] = useState<T | undefined>();
  const open = (next: T) => {
    if (form === undefined) {
      setForm(next);
    } else if (next !== form) {
      unsavedChanges.whenDiscarded(() => setForm(next), ACTION_FORM);
    }
  };
  const close = () => setForm(undefined);
  return { form, open, close };
}

/**
 * Ca `useActionForm`, pentru fișa pe care stă și un alt formular, ținut montat într-un tab (justificarea prețurilor): alt formular sau o
 * acțiune directă pe documentul salvat întreabă de tot ce e început, apoi golește formularele. `round` intră în `key`-ul celui montat.
 * Acțiunea după care fișa se părăsește (anularea ciornei) cere `screen`: se pierde și ce nu ține de formulare (raza `page`).
 */
export function useDocumentForms<T extends string>() {
  const [form, setForm] = useState<T | undefined>();
  const [round, setRound] = useState(0);
  const leaveForms = (next: T | undefined, work?: () => void, asks: Exclude<AskScope, 'confirmed'> = 'form') =>
    unsavedChanges.whenDiscarded(
      () => {
        setForm(next);
        setRound((n) => n + 1);
        work?.();
      },
      asks === 'screen' ? undefined : asks,
    );
  return { form, round, show: setForm, leaveForms };
}
