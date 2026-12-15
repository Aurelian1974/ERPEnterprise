import { useEffect } from 'react';

/**
 * Reporneste formularul pe valorile inregistrarii cand se schimba inregistrarea sau versiunea ei (`on`: de obicei id-ul si
 * rowVersion). Formularul nu se demonteaza cu un `key` nou, ca fisa si componentele Syncfusion sa nu se redeseneze (UI-12).
 */
export function useFormReset<V>(form: { reset: (values: V) => void }, defaults: V, on: readonly unknown[]): void {
  // eslint-disable-next-line react-hooks/exhaustive-deps -- repornirea urmeaza inregistrarea (`on`), nu fiecare obiect nou de valori implicite
  useEffect(() => form.reset(defaults), on);
}
