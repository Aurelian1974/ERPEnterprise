import { useCallback, useState } from 'react';
import { typedDecimal } from '../format/typedNumber';
import { useUnsavedChanges, type ChangeScope } from './UnsavedChanges';

type Values = Readonly<Record<string, unknown>>;
const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);
/**
 * Valoarea fără forma ei: textul fără spațiile de la capete, zecimalele citite ca în ecrane („1.500,50” = „1500.5000”), listele indiferent de
 * ordine. Fără versiune, numai așa se deosebește propria salvare curățată de server („250” → „250.0000”) de modificarea altcuiva. „1.500” e
 * forma serverului (1,5): scris de mână nu se poate salva.
 */
const canonical = (value: unknown): string => {
  if (typeof value === 'string') {
    const text = value.trim();
    const decimal = /^-?\d+\.\d+$/.test(text) ? text : /[\s,.]/.test(text) ? typedDecimal(text) : undefined;
    return JSON.stringify(decimal?.includes('.') === true ? decimal.replace(/\.?0+$/, '') : (decimal ?? text));
  }
  if (Array.isArray(value)) return `[${value.map(canonical).sort().join()}]`;
  if (typeof value !== 'object' || value === null) return JSON.stringify(value) ?? 'null';
  const fields = Object.entries(value).filter(([, field]) => field !== undefined);
  return `{${fields
    .map(([key, field]) => `${key}:${canonical(field)}`)
    .sort()
    .join()}}`;
};
const keysOf = (...values: readonly Values[]) => [...new Set(values.flatMap((v) => Object.keys(v)))];

interface State {
  /** Datele citite de la care pornesc modificările; un câmp e atins când schița diferă de ele. */
  readonly base: Values;
  readonly draft: Values;
  /** Versiunea de la care pornește salvarea: ultima citită sau cea întoarsă de propria salvare. */
  readonly version: string | null;
  /** Câmpurile atinse, schimbate între timp și de altcineva, cu versiunea dinaintea schimbării. */
  readonly conflicts: Readonly<Record<string, string | null>>;
  readonly seen: Values;
  readonly seenVersion: string | null;
  readonly seenAt: number | undefined;
}

const isTouched = (state: Pick<State, 'draft' | 'base'>, key: string) => !same(state.draft[key], state.base[key]);
/** Un câmp adus la valoarea de pe server nu mai e în conflict, nici dacă se schimbă din nou. */
const unresolved = (conflicts: State['conflicts'], state: Pick<State, 'draft' | 'base'>) =>
  Object.fromEntries(Object.entries(conflicts).filter(([key]) => isTouched(state, key)));

function merge(state: State, server: Values, version: string | null, readAt: number | undefined, unseen: readonly string[]): State {
  const draft: Record<string, unknown> = {};
  const conflicts: Record<string, string | null> = { ...state.conflicts };
  // La versiunea propriei salvări, diferențele față de schița trimisă sunt valorile curățate de server („12” → „12.00”), nu altcineva.
  const isOwn = version !== null && version === state.version;
  const isEqual = version === null ? (a: unknown, b: unknown) => canonical(a) === canonical(b) : same;
  for (const key of keysOf(state.base, state.draft, server)) {
    const keeps = isTouched(state, key);
    draft[key] = keeps ? state.draft[key] : server[key];
    if (keeps && !isOwn && !(key in conflicts) && (unseen.includes(key) || !isEqual(server[key], state.base[key]))) {
      conflicts[key] = state.version;
    }
  }
  return { base: server, draft, version, conflicts: unresolved(conflicts, { draft, base: server }), seen: server, seenVersion: version, seenAt: readAt };
}

/**
 * Schița unui formular care rămâne pe ecran la reîncărcarea datelor lui (UI-12, UI-18), cu garda inclusă. La fiecare recitire,
 * câmpurile neatinse iau valorile noi, iar cele scrise rămân; altfel salvarea ar trimite valorile de la deschidere cu versiunea
 * nouă și ar suprascrie, fără refuz, modificarea altui utilizator. Cât un câmp scris aici e schimbat și de altcineva, `version`
 * rămâne cea dinaintea acelei schimbări, iar serverul refuză salvarea; câmpul adus la valoarea de pe server nu mai e în conflict.
 *
 * `server` are numai câmpurile formularului; listele se dau sortate (se compară textul lor JSON). `saved` se apelează după
 * salvarea reușită, cu schița trimisă și versiunea întoarsă de server, înaintea recitirii; garda află pe loc, deci formularul poate
 * naviga imediat după el. O schiță salvată numai în parte rămâne păzită. `reset` („Anulează”, „Renunț”) revine la ultimele valori citite sau salvate și întoarce versiunea lor, pentru
 * o acțiune care pleacă pe loc de la înregistrarea salvată. `acted` reține versiunea întoarsă de o acțiune proprie care nu schimbă câmpurile
 * (activare, aprobare), înaintea recitirii; numai de la o acțiune căreia i s-a trimis versiunea, altfel ar ascunde modificarea altcuiva.
 * Unde serverul nu ține o versiune, nu poate refuza salvarea: `isChanged` spune că un câmp scris aici a fost schimbat între timp și de
 * altcineva, iar ecranul oprește singur trimiterea; valoarea citită se compară cu cea trimisă, fără forma ei. Ecranul dă și `readAt`, momentul
 * citirii (`dataUpdatedAt`): dacă recitirea de după salvare eșuează și altcineva pune la loc valoarea dinainte, citirea următoare e identică cu cea
 * de pe ecran și numai după moment se vede că e alta. `base` are ultimele valori citite sau salvate.
 * `unseen` = câmpurile pe care serverul nu le întoarce niciodată (parole, secrete): schimbarea lor de altcineva nu se vede din valoare, deci cât
 * sunt scrise aici, orice versiune nouă a altcuiva e un conflict.
 * `editable` false (altcineva a validat documentul ori a închis acordul): ce s-a scris nu se mai poate salva și nu mai e o modificare,
 * deci schița revine la datele citite; altfel ecranul ar arăta și ar păzi valori care nu mai pleacă nicăieri.
 */
export function useMergedDraft<T extends object>(
  server: T,
  version: string | null = null,
  scope?: ChangeScope,
  editable = true,
  readAt?: number,
  unseen: readonly (keyof T & string)[] = [],
): {
  readonly draft: T;
  readonly base: T;
  readonly isDirty: boolean;
  readonly isChanged: boolean;
  readonly set: (patch: Partial<T>) => void;
  readonly version: string | null;
  readonly saved: (sent: T, version?: string) => void;
  readonly acted: (version: string) => void;
  readonly reset: () => string | null;
} {
  const read = server as Values;
  const [state, setState] = useState<State>({ base: read, draft: read, version, conflicts: {}, seen: read, seenVersion: version, seenAt: readAt });
  if (readAt !== state.seenAt || version !== state.seenVersion || !same(read, state.seen)) {
    // Ajustare la randare (UI-19): datele recitite intră în aceeași desenare cu restul ecranului.
    setState(merge(state, read, version, readAt, unseen));
  }
  const isDirty = keysOf(state.base, state.draft).some((key) => isTouched(state, key));
  if (!editable && isDirty) {
    setState((s) => ({ ...s, draft: s.base, conflicts: {} }));
  }
  const { markClean } = useUnsavedChanges(isDirty, scope);
  const set = useCallback(
    (patch: Partial<T>) =>
      setState((s) => {
        const draft = { ...s.draft, ...patch };
        return { ...s, draft, conflicts: unresolved(s.conflicts, { draft, base: s.base }) };
      }),
    [],
  );
  const { draft: written } = state;
  const saved = useCallback(
    (sent: T, newVersion?: string) => {
      setState((s) => ({ ...s, base: sent as Values, conflicts: {}, version: newVersion ?? s.version }));
      // O parte salvată (un rând, o bifă) nu face curat ce a rămas scris lângă ea.
      if (keysOf(written, sent as Values).every((key) => same(written[key], (sent as Values)[key]))) {
        markClean();
      }
    },
    [markClean, written],
  );
  const acted = useCallback((newVersion: string) => setState((s) => ({ ...s, version: newVersion })), []);
  const current = state.version;
  const reset = useCallback(() => {
    setState((s) => ({ ...s, draft: s.base, conflicts: {} }));
    return current;
  }, [current]);
  const [first] = Object.values(state.conflicts);
  return {
    draft: state.draft as T,
    base: state.base as T,
    isDirty,
    isChanged: first !== undefined,
    set,
    version: first === undefined ? state.version : first,
    saved,
    acted,
    reset,
  };
}
