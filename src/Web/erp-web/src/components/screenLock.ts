/**
 * Zona de lucru, blocată cât rulează o salvare sau altă acțiune pe server (UI-18). Cât așteaptă răspunsul și reîncărcarea de după el,
 * utilizatorul ar putea scrie în același formular ori deschide alt rând, iar răspunsul i-ar șterge fără întrebare ce a scris. Acțiunile
 * intră aici prin `useExclusive`; `WorkArea` arată starea în pagină.
 */
type Listener = () => void;

const running = new Set<symbol>();
const listeners = new Set<Listener>();
/** Elementul cu focus la pornirea acțiunii, urmat de cele care îl cuprind: după o reîncărcare, el poate să nu mai fie în pagină. */
let origin: readonly Element[] = [];
/** Unde se muta focusul când s-a pierdut: cât se tratează ieșirea din câmp (salvare la `onBlur`), nu îl are încă niciun element. */
let destination: Element | null = null;

const withAncestors = (element: Element | null): readonly Element[] => {
  const path: Element[] = [];
  for (let e = element; e !== null; e = e.parentElement) {
    path.push(e);
  }
  return path;
};

const emit = () => {
  for (const listener of listeners) {
    listener();
  }
};

export const screenLock = {
  isLocked(this: void): boolean {
    return running.size > 0;
  },
  /** Blochează zona de lucru; funcția întoarsă ridică blocarea acestei acțiuni. Ecranul se deblochează după ultima. */
  acquire(): () => void {
    const action = Symbol('action');
    if (running.size === 0) {
      const focused = document.activeElement;
      origin = withAncestors(focused === null || focused === document.body ? destination : focused);
    }
    running.add(action);
    emit();
    return () => {
      if (running.delete(action)) {
        emit();
      }
    };
  },
  /** S-a deschis alt ecran: acțiunile celui părăsit, încă în lucru, nu îl blochează. */
  clear(this: void): void {
    if (running.size > 0) {
      running.clear();
      origin = [];
      emit();
    }
  },
  /** Focusul pleacă spre `target` (`null`: nicăieri sau a ajuns deja). */
  focusMovingTo(this: void, target: Element | null): void {
    destination = target;
  },
  /** De unde a pornit acțiunea: elementul cu focus, apoi cele care îl cuprind, dinspre interior. */
  origin(this: void): readonly Element[] {
    return origin;
  },
  subscribe(this: void, listener: Listener): () => void {
    listeners.add(listener);
    return () => listeners.delete(listener);
  },
};
