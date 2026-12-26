import { unsavedChanges, type DiscardScope } from './UnsavedChanges';

interface Versioned {
  readonly id?: number | null;
  readonly rowVersion?: string | null;
  /** Deosebește două înregistrări nesalvate: copia uneia existente de una goală. */
  readonly code?: string | null;
}

/**
 * Deschide o înregistrare într-un formular al ecranului (UI-18): cu modificări nesalvate în fișă întreabă întâi, iar pentru
 * înregistrarea deja deschisă, la aceeași versiune, nu face nimic. Un formular nou și gol e tot „aceeași înregistrare” cât e deschis.
 *
 * `scope`, când pe ecran stau mai multe formulare: raza dată și gărzii formularului (`card:<nume>`), ca întrebarea să privească numai
 * formularul care se înlocuiește, nu și pe cel început alături, care rămâne deschis.
 */
export function openRecord<T extends Versioned>(current: Versioned | undefined, next: T, open: (next: T) => void, scope: DiscardScope = 'form'): void {
  if (
    current !== undefined &&
    (current.id ?? 0) === (next.id ?? 0) &&
    (current.rowVersion ?? null) === (next.rowVersion ?? null) &&
    (current.code ?? '') === (next.code ?? '')
  ) {
    return;
  }
  unsavedChanges.whenDiscarded(() => open(next), scope);
}
