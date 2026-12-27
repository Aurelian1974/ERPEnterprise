import { useEffect, useLayoutEffect, useRef, useSyncExternalStore, type ReactNode } from 'react';
import { useLocation } from 'react-router';
import { explainAmbiguousNumbers } from './ambiguousFields';
import { useNotifier } from './Notifier';
import { screenLock } from './screenLock';

/** Ce ar face o alegere într-o listă deschisă: mausul, tastele și textul scris în căutarea ei. */
const inputEvents = ['pointerdown', 'mousedown', 'mouseup', 'click', 'keydown', 'beforeinput'] as const;

/**
 * Elementul e într-o listă sau într-un calendar deschis din zona de lucru? Componentele Syncfusion le pun direct în `<body>`, unde `inert`
 * nu ajunge, și le leagă prin `aria-owns` de câmpul care le-a deschis. Restul din `<body>` nu e al ecranului: listele antetului,
 * notificările, linkul unei descărcări.
 */
const inListOf = (main: HTMLElement, element: Element) =>
  [...main.querySelectorAll('[aria-owns]')].some((field) => {
    const list = document.getElementById(field.getAttribute('aria-owns') ?? '');
    return list !== null && !main.contains(list) && list.contains(element);
  });

/** Primește focusul fără să fie oprire pentru Tab: fără contur, ca zona din jurul câmpului dispărut să nu pară aleasă (UI-12). */
function focusRest(element: HTMLElement): boolean {
  const isAdded = !element.hasAttribute('tabindex');
  const leave = () => {
    element.classList.remove('focus-rest');
    if (isAdded) {
      element.removeAttribute('tabindex');
    }
  };
  if (isAdded) {
    element.tabIndex = -1;
  }
  element.classList.add('focus-rest');
  element.addEventListener('blur', leave, { once: true });
  element.focus({ preventScroll: true });
  if (document.activeElement === element) {
    return true;
  }
  element.removeEventListener('blur', leave);
  leave();
  return false;
}

/**
 * Focusul revine la elementul din care a pornit acțiunea (la salvarea pornită de ieșirea din câmp, la cel spre care mergea). Dacă
 * reîncărcarea l-a înlocuit ori a rămas dezactivat (nu mai e nimic de salvat), îl primește cel mai apropiat element rămas care îl
 * cuprindea, ca Tab să continue de acolo și tastele ecranului să lucreze.
 */
function restoreFocus(main: HTMLElement) {
  for (const element of screenLock.origin()) {
    if (!(element instanceof HTMLElement) || !main.contains(element)) {
      continue;
    }
    if (element.tabIndex < 0 && !element.matches('button, input, select, textarea, a, fieldset')) {
      if (focusRest(element)) {
        return;
      }
      continue;
    }
    element.focus({ preventScroll: true });
    if (document.activeElement === element) {
      return;
    }
  }
}

/**
 * Zona de lucru a aplicației (`<main>`): cât rulează o acțiune pe server nu primește text, clicuri sau taste (`screenLock`), fără nicio
 * schimbare vizibilă (UI-12). Meniul, antetul și dialogul modificărilor nesalvate sunt în afara ei, deci rămân active.
 */
export function WorkArea({ children }: { readonly children: ReactNode }) {
  const locked = useSyncExternalStore(screenLock.subscribe, screenLock.isLocked);
  const area = useRef<HTMLElement | null>(null);
  const { pathname } = useLocation();
  const { notify } = useNotifier();

  // De așezare: ecranul nou își poate porni propriile acțiuni abia după aceea.
  useLayoutEffect(() => screenLock.clear, [pathname]);

  // Pe document, la captură: înaintea lui `onBlur` din ecran, care poate porni o salvare.
  useEffect(() => {
    const leaving = (event: FocusEvent) => screenLock.focusMovingTo(event.relatedTarget instanceof Element ? event.relatedTarget : null);
    const arrived = () => screenLock.focusMovingTo(null);
    document.addEventListener('focusout', leaving, true);
    document.addEventListener('focusin', arrived, true);
    return () => {
      document.removeEventListener('focusout', leaving, true);
      document.removeEventListener('focusin', arrived, true);
      arrived();
    };
  }, []);

  useEffect(() => explainAmbiguousNumbers(notify), [notify]);

  useEffect(() => {
    const main = area.current;
    if (!locked || main === null) {
      return;
    }
    // Ecranele își ascultă tastele (F9, săgețile din liste) pe fereastră, deci le primesc și cu focusul în meniu. Evenimentul se oprește
    // la document: meniul și antetul l-au tratat deja, iar fereastra nu îl mai primește.
    const beforeWindow = (event: KeyboardEvent) => event.stopPropagation();
    const inList = (event: Event) => {
      if (event.target instanceof Element && inListOf(main, event.target)) {
        event.stopImmediatePropagation();
        event.preventDefault();
      }
    };
    document.addEventListener('keydown', beforeWindow);
    for (const name of inputEvents) {
      document.addEventListener(name, inList, true);
    }
    return () => {
      document.removeEventListener('keydown', beforeWindow);
      for (const name of inputEvents) {
        document.removeEventListener(name, inList, true);
      }
      // Numai dacă focusul l-a pierdut blocarea, nu și dacă utilizatorul l-a mutat între timp în meniu.
      if (document.activeElement === document.body) {
        restoreFocus(main);
      }
    };
  }, [locked]);

  return (
    <main ref={area} className="main" id="main" tabIndex={-1} inert={locked} aria-busy={locked}>
      {children}
    </main>
  );
}
