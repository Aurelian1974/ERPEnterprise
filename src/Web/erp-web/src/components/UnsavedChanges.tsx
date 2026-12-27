import { useCallback, useEffect, useId, useLayoutEffect, useRef, useSyncExternalStore } from 'react';
import { useBlocker, useLocation, type Location } from 'react-router';
import { t } from '../i18n';

/**
 * Garda modificarilor nesalvate (UI-18): o fisa cu modificari nu se paraseste fara confirmare.
 *
 * Fiecare formular isi anunta starea prin useUnsavedChanges(isDirty). Un singur UnsavedChangesGuard, in cadrul
 * aplicatiei, opreste navigarile (React Router permite un singur blocker activ), reimprospatarea paginii si, la cerere,
 * schimbarea nodului curent din antet. Formularul isi anunta starea intr-un efect de asezare, deci garda o afla dupa
 * randarea lui: cine o citeste o face intr-un handler sau intr-un efect de asezare al sau (efectele copiilor ruleaza
 * inaintea parintelui), nu la randare. markClean e sincron: dupa o salvare reusita formularul se marcheaza curat inainte sa navigheze spre
 * inregistrarea salvata, altfel garda si-ar bloca propria salvare.
 */

type Listener = () => void;

/**
 * Ce se pierde cand se inchide sau se schimba numai fisa: `form` (implicit) tine de fisa deschisa; `page` tine de tot ecranul
 * (de exemplu bifele din lista de langa fisa), deci alegerea altui rand nu intreaba de ele, dar plecarea de pe ecran da.
 * `card:<nume>` e un formular dintr-un card sau un tab care sta pe ecran langa altele: alt rand deschis in cardul lui intreaba
 * numai de el, iar inchiderea fisei intregi (`form`) il cuprinde.
 */
export type ChangeScope = 'page' | DiscardScope;
/** De ce modificari intreaba o actiune: de toata fisa deschisa sau numai de formularul unui card. */
export type DiscardScope = 'form' | `card:${string}`;
/**
 * De ce modificări întreabă o scriere pornită prin `useExclusive`: ca `DiscardScope`; `screen`, de tot ce e nesalvat pe ecran; `confirmed`, de
 * nimic, fiindcă acțiunea șterge chiar fișa în care sunt scrise.
 */
export type AskScope = 'screen' | 'confirmed' | DiscardScope;

const dirty = new Map<string, ChangeScope>();
/** Starea anuntata de fiecare formular afisat: dupa „Renunt”, cel care ramane pe ecran cu modificarile lui se anunta din nou. */
const mounted = new Map<string, { readonly isDirty: boolean; readonly scope: ChangeScope }>();
const listeners = new Set<Listener>();
let pending: ((discard: boolean) => void) | undefined;
/** Actiunea pornita de „Renunt” ruleaza inainte ca formularul golit de ea sa fie desenat din nou. */
let isDiscarding = false;
const concerns = (scope: ChangeScope, only: DiscardScope | undefined) => only === undefined || scope === only || (only === 'form' && scope !== 'page');
const nothingToLose = (only?: DiscardScope) => ![...dirty.values()].some((scope) => concerns(scope, only));

const emit = () => {
  for (const listener of listeners) {
    listener();
  }
};

/** Dupa „Renunt”: formularul care a ramas pe ecran cu ce era scris in el e din nou pazit. */
const announceMounted = () => {
  for (const [id, state] of mounted) {
    unsavedChanges.set(id, state.isDirty, state.scope);
  }
};

export const unsavedChanges = {
  any(this: void): boolean {
    return dirty.size > 0;
  },
  /** Exista modificari in fisa deschisa (fara cele ale ecranului intreg). */
  anyInForm(this: void): boolean {
    return !nothingToLose('form');
  },
  /** Întrebarea ar avea ce pierde: `confirmDiscard` cu aceeași rază ar aștepta un răspuns. */
  wouldAsk(this: void, only?: DiscardScope): boolean {
    return !nothingToLose(only);
  },
  set(id: string, isDirty: boolean, scope: ChangeScope = 'form'): void {
    const had = dirty.has(id);
    if (isDirty && dirty.get(id) !== scope) {
      dirty.set(id, scope);
      emit();
    } else if (!isDirty && had) {
      dirty.delete(id);
      emit();
    }
  },
  clear(): void {
    if (dirty.size > 0) {
      dirty.clear();
      emit();
    }
  },
  /**
   * Pentru actiunile care nu sunt navigari: true daca utilizatorul renunta la modificari. `form` intreaba numai de fisa
   * deschisa (alt rand, alt tab al ecranului), `card:<nume>` numai de formularul acelui card; fara argument, de tot ce e nesalvat.
   */
  confirmDiscard(only?: DiscardScope): Promise<boolean> {
    if (nothingToLose(only)) {
      return Promise.resolve(true);
    }
    pending?.(false);
    return new Promise((resolve) => {
      pending = (discard) => {
        pending = undefined;
        if (discard) {
          for (const [id, scope] of dirty) {
            if (concerns(scope, only)) {
              dirty.delete(id);
            }
          }
          isDiscarding = true;
          setTimeout(() => {
            isDiscarding = false;
            announceMounted();
          }, 0);
        }
        resolve(discard);
        emit();
      };
      emit();
    });
  },
  /**
   * Pentru campurile de filtrare scrise de la tastatura (luna, anul): fara modificari nesalvate, actiunea ruleaza pe loc. Dupa
   * un `await`, React ar pune intai valoarea veche inapoi in camp si ar strica scrierea cifra cu cifra.
   */
  whenDiscarded(action: () => void, only?: DiscardScope): void {
    if (nothingToLose(only)) {
      action();
      return;
    }
    void this.confirmDiscard(only).then((discard) => {
      if (discard) {
        action();
      }
    });
  },
  /** Exista o confirmare ceruta de confirmDiscard care asteapta raspuns. */
  isAsking(this: void): boolean {
    return pending !== undefined;
  },
  /** Tocmai s-a renuntat la modificari: campurile de pe ecran pot arata inca textul la care s-a renuntat. */
  isDiscarding(this: void): boolean {
    return isDiscarding;
  },
  answer(discard: boolean): void {
    pending?.(discard);
  },
  subscribe(this: void, listener: Listener): () => void {
    listeners.add(listener);
    return () => listeners.delete(listener);
  },
};

/** O navigare se opreste numai daca schimba ecranul sau inregistrarea (ruta ori parametrii), nu doar ancora. */
export function shouldBlock(hasChanges: boolean, current: Pick<Location, 'pathname' | 'search'>, next: Pick<Location, 'pathname' | 'search'>): boolean {
  return hasChanges && (current.pathname !== next.pathname || current.search !== next.search);
}

/**
 * Inregistreaza starea unui formular la garda. Intoarce markClean, de apelat dupa o salvare reusita, inainte de navigarea
 * spre inregistrarea salvata (formularul trebuie resetat pe valorile salvate in acelasi pas).
 */
export function useUnsavedChanges(isDirty: boolean, scope: ChangeScope = 'form'): { markClean: () => void } {
  const id = useId();
  // Efecte de asezare: garda afla starea inaintea desenarii, iar ecranul care muta fisa dupa ea (useGuardedSelection) o
  // face in acelasi cadru.
  useLayoutEffect(() => {
    mounted.set(id, { isDirty, scope });
    unsavedChanges.set(id, isDirty, scope);
  }, [id, isDirty, scope]);
  useLayoutEffect(
    () => () => {
      mounted.delete(id);
      unsavedChanges.set(id, false);
    },
    [id],
  );
  const markClean = useCallback(() => {
    mounted.set(id, { isDirty: false, scope });
    unsavedChanges.set(id, false);
  }, [id, scope]);
  return { markClean };
}

/** Garda si dialogul ei; se pune o singura data, in cadrul aplicatiei (AppShell). */
export function UnsavedChangesGuard() {
  const hasChanges = useSyncExternalStore(unsavedChanges.subscribe, unsavedChanges.any);
  const asking = useSyncExternalStore(unsavedChanges.subscribe, unsavedChanges.isAsking);
  const blocker = useBlocker(({ currentLocation, nextLocation }) => shouldBlock(unsavedChanges.any(), currentLocation, nextLocation));

  // O navigare acceptata poate ramane pe acelasi ecran (alt parametru in adresa): formularele lui se anunta din nou.
  const { key: locationKey } = useLocation();
  useEffect(announceMounted, [locationKey]);

  // Reimprospatarea sau inchiderea paginii: browserul arata propria intrebare.
  useEffect(() => {
    if (!hasChanges) {
      return;
    }
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      // Starea din clipa plecarii: dupa „Renunt” sau „Schimb firma” nu se mai intreaba o data.
      if (unsavedChanges.any()) {
        event.preventDefault();
      }
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [hasChanges]);

  const open = blocker.state === 'blocked' || asking;
  const stay = () => (blocker.state === 'blocked' ? blocker.reset() : unsavedChanges.answer(false));
  const discard = () => {
    if (blocker.state === 'blocked') {
      unsavedChanges.clear();
      blocker.proceed();
    } else {
      unsavedChanges.answer(true);
    }
  };

  return <ConfirmLeaveDialog open={open} title={t('unsaved.title')} text={t('unsaved.text')} leave={t('unsaved.discard')} onStay={stay} onLeave={discard} />;
}

interface ConfirmLeaveDialogProps {
  readonly open: boolean;
  readonly title: string;
  readonly text: string;
  /** Textul butonului care pleaca de pe ecran. */
  readonly leave: string;
  /** Plecarea e confirmata si in curs: butoanele nu mai raspund. */
  readonly busy?: boolean;
  readonly onStay: () => void;
  readonly onLeave: () => void;
}

/** Dialogul de confirmare: <dialog> nativ (focus captiv, Escape = Raman), stilizat cu tokenii temei (UI-13, UI-14). */
export function ConfirmLeaveDialog({ open, title, text, leave, busy = false, onStay, onLeave }: ConfirmLeaveDialogProps) {
  const dialog = useRef<HTMLDialogElement | null>(null);
  const titleId = useId();
  const textId = useId();

  useEffect(() => {
    const element = dialog.current;
    if (element === null) {
      return;
    }
    if (open && !element.open) {
      // jsdom si browserele vechi nu au showModal: atunci dialogul se deschide fara fundal modal.
      if (typeof element.showModal === 'function') {
        element.showModal();
      } else {
        element.setAttribute('open', '');
      }
    } else if (!open && element.open) {
      if (typeof element.close === 'function') {
        element.close();
      } else {
        element.removeAttribute('open');
      }
    }
  }, [open]);

  return (
    <dialog
      ref={dialog}
      className="confirm-dialog"
      aria-labelledby={titleId}
      aria-describedby={textId}
      onCancel={(event) => {
        // Escape: dialogul se inchide prin starea lui, nu de browser, ca garda sa afle raspunsul.
        event.preventDefault();
        if (!busy) {
          onStay();
        }
      }}
    >
      <h2 id={titleId}>{title}</h2>
      <p id={textId} aria-live="polite">
        {text}
      </p>
      <div className="actions">
        <button type="button" className="btn ghost" disabled={busy} onClick={onLeave}>
          {leave}
        </button>
        {/* „Raman” e alegerea implicita: primeste focusul, deci Enter nu pierde modificarile. */}
        <button type="button" className="btn primary" disabled={busy} onClick={onStay} autoFocus>
          {t('unsaved.stay')}
        </button>
      </div>
    </dialog>
  );
}
