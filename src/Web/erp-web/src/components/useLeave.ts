import { useNavigate } from 'react-router';
import { unsavedChanges } from './UnsavedChanges';

/**
 * Plecarea care nu întreabă de modificările nesalvate (UI-18): „Anulează” e o renunțare voită, iar înregistrarea tocmai ștearsă nu mai
 * are ce păstra. După „Renunț” de la o ștergere formularele rămase pe ecran se anunță din nou, deci `navigate` singur ar întreba iar.
 */
export function useLeave(): (to: string) => void {
  const navigate = useNavigate();
  return (to) => {
    unsavedChanges.clear();
    void navigate(to);
  };
}
