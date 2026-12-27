import { ambiguousNumberMessage } from '../format/typedNumber';

/** Câmpurile numerice ale ecranelor. `type="number"` nu intră: browserul dă textul deja citit după limba lui. */
const NUMERIC = 'input[inputmode="decimal"], input.num:not([type="number"])';

type Show = (message: string, kind: 'error') => void;

const messageOf = (element: Element): string | undefined =>
  element instanceof HTMLInputElement && element.matches(NUMERIC) && !element.matches(':disabled') && !element.readOnly
    ? ambiguousNumberMessage(element.value)
    : undefined;

/** Câmpul e pe ecran, nu într-un tab păstrat în pagină, dar ascuns. */
const isVisible = (field: Element) => field.closest('[hidden]') === null;

/** Ieșirea din câmp și salvarea pornită de același clic spun un singur lucru: aceeași explicație nu se repetă în acest interval. */
const SAME_ACTION_MS = 1000;
let told: { readonly field: Element; readonly message: string; readonly at: number } | undefined;

function tell(field: Element, message: string, show: Show) {
  const at = performance.now();
  if (told?.field === field && told.message === message && at - told.at < SAME_ACTION_MS) {
    return;
  }
  told = { field, message, at };
  show(message, 'error');
}

/** Câmpul părăsit prin clicul pe un buton: se explică după ce butonul și-a făcut treaba. */
let left: { readonly field: HTMLInputElement; readonly message: string } | undefined;

/** Butonul apăsat șterge chiar fișa în care e scris numărul: nu mai e nimic de explicat, deși fișa dispare abia după răspunsul serverului. */
export function forgetLeftField(): void {
  left = undefined;
}

/**
 * Orice ieșire dintr-un câmp cu o scriere ambiguă o explică (R239). La clicul pe un buton, după ce butonul și-a făcut treaba: „Anulează” scoate
 * scrierea, deci nu mai e nimic de spus. Butonul unui tab scoate câmpul din pagină cu scrierea păstrată, deci acolo se spune imediat.
 * Focusul îl întoarce numai oprirea unei scrieri: `refuseAmbiguousNumbers` din `useExclusive` sau din `useErrorStop`.
 */
export function explainAmbiguousNumbers(show: Show): () => void {
  let pressed = false;
  const press = () => {
    pressed = true;
    left = undefined;
  };
  const leave = ({ target, relatedTarget }: FocusEvent) => {
    const message = target instanceof HTMLInputElement ? messageOf(target) : undefined;
    if (message === undefined || !(target instanceof HTMLInputElement)) {
      return;
    }
    if (pressed && relatedTarget instanceof HTMLButtonElement && relatedTarget.getAttribute('role') !== 'tab') {
      left = { field: target, message };
      return;
    }
    tell(target, message, show);
  };
  /** Revenirea în câmp îl explică din nou: notificarea de la ieșire a dispărut, iar butonul de salvare al unor formulare e oprit cât câmpul e greșit. */
  const enter = ({ target }: FocusEvent) => {
    const message = target instanceof HTMLInputElement ? messageOf(target) : undefined;
    if (message !== undefined && target instanceof HTMLInputElement) {
      tell(target, message, show);
    }
  };
  const afterClick = () => {
    const leaving = left;
    left = undefined;
    if (leaving === undefined || !leaving.field.isConnected || messageOf(leaving.field) !== leaving.message) {
      return;
    }
    tell(leaving.field, leaving.message, show);
  };
  const release = () => {
    pressed = false;
    // Clicul vine imediat după ridicarea butonului, înaintea temporizatorului.
    setTimeout(afterClick, 0);
  };
  document.addEventListener('pointerdown', press, true);
  document.addEventListener('focusin', enter);
  document.addEventListener('focusout', leave);
  document.addEventListener('pointerup', release, true);
  document.addEventListener('pointercancel', release, true);
  return () => {
    document.removeEventListener('pointerdown', press, true);
    document.removeEventListener('focusin', enter);
    document.removeEventListener('focusout', leave);
    document.removeEventListener('pointerup', release, true);
    document.removeEventListener('pointercancel', release, true);
  };
}

/**
 * Cât pe ecran e un număr care se poate citi în două feluri („1.500”), nicio scriere nu pleacă (R239): câmpul primește focusul, iar mesajul
 * arată ambele scrieri. Verificarea e aici, nu în fiecare ecran, fiindcă unele sar peste cantitatea pe care nu o pot citi. Un tab ascuns are
 * salvarea lui, deci nu oprește nimic altceva; formularul cu mai multe secțiuni își oprește singur câmpurile ascunse.
 */
export function refuseAmbiguousNumbers(show: Show): boolean {
  for (const field of document.querySelectorAll<HTMLInputElement>(NUMERIC)) {
    const message = messageOf(field);
    if (message !== undefined && isVisible(field)) {
      field.focus();
      tell(field, message, show);
      return true;
    }
  }
  return false;
}
