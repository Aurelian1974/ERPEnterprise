import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react';
import type { QueryKey } from '@tanstack/react-query';
import { useForm, type DefaultValues, type FieldValues, type Resolver, type UseFormReturn } from 'react-hook-form';
import { t } from '../i18n';
import { applyServerErrors } from './forms';
import { useNotifier } from './Notifier';
import { openRecord } from './openRecord';
import { useUnsavedChanges, type DiscardScope } from './UnsavedChanges';
import { useFormReset } from './useFormReset';
import { useServerAction } from './useServerAction';

// Formularele React Hook Form ale fiselor (UI-10, UI-11, UI-18): fisa care ramane pe ecran dupa salvare (`useMergedForm`, `useRecordForm`)
// si randul unei liste deschis sub ea (`useOpenRow`, `useRowForm`), salvate la fel (`useFormSave`).

type Values = Readonly<Record<string, unknown>>;

const same = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);
const isGroup = (value: unknown): value is Values => typeof value === 'object' && value !== null && !Array.isArray(value);

/** Valorile pe calea lor din formular; un grup de campuri (proprietatile fisei) se compara camp cu camp, o lista intreaga. */
const byPath = (values: Values): Values =>
  Object.fromEntries(
    Object.entries(values).flatMap(([key, value]) => (isGroup(value) ? Object.entries(value).map(([sub, v]) => [`${key}.${sub}`, v]) : [[key, value]])),
  );

/** Valorile citite, cu cele de pe caile date puse in locul lor. */
const withPaths = (values: Values, paths: Values): Values =>
  Object.fromEntries(
    Object.entries(values).map(([key, value]) => [
      key,
      isGroup(value)
        ? Object.fromEntries(Object.entries(value).map(([sub, v]) => [sub, `${key}.${sub}` in paths ? paths[`${key}.${sub}`] : v]))
        : key in paths
          ? paths[key]
          : value,
    ]),
  );

const noFields: readonly string[] = [];

interface Read {
  /** Datele citite, ca text: la aceleasi date formularul nu se atinge. */
  readonly seen: string;
  readonly seenVersion: string | null;
  /** Valorile de la care pornesc modificarile, ca text: cele citite sau cele trimise de propria salvare. */
  readonly base: string;
  readonly version: string | null;
  /** Versiunea intoarsa de o actiune proprie din alt tab al fisei, cat datele cu ea nu au ajuns inca aici. */
  readonly own: string | null;
  /** Campurile scrise aici si schimbate intre timp si de altcineva, cu versiunea dinaintea schimbarii. */
  readonly conflicts: Readonly<Record<string, string | null>>;
  readonly editable: boolean;
}

/**
 * Ca `useMergedDraft`, pentru un formular React Hook Form care ramane pe ecran la reincarcarea datelor lui: campurile neatinse iau valorile
 * noi, cele scrise raman. Cat un camp scris aici e schimbat si de altcineva, `version()` ramane cea dinaintea acelei schimbari, deci serverul
 * refuza salvarea. `saved` se apeleaza dupa raspunsul reusit, inaintea recitirii: daca recitirea esueaza, salvarea urmatoare pleaca de la ce
 * s-a salvat acum (`base` = acele valori). `acted` retine versiunea intoarsa de o actiune proprie din alt tab al fisei: datele care sosesc cu ea
 * nu sunt modificarea altcuiva. Versiunea cu care pleaca salvarea se schimba abia odata cu datele, altfel valorile vechi ar trece peste ce a
 * scris actiunea. Numai de la o actiune careia i s-a trimis versiunea, altfel ar ascunde modificarea altcuiva. `cancel` („Anuleaza”) revine la
 * ultimele valori citite sau salvate. Garda e inclusa; `editable` false = fisa numai de citit: ce s-a scris nu se mai poate salva, deci
 * formularul revine la datele citite.
 *
 * `unseen` = campurile pe care serverul nu le intoarce niciodata (CNP): schimbarea lor de altcineva nu se vede din valoare, deci cat sunt
 * scrise aici, orice versiune noua a altcuiva e un conflict.
 *
 * Ecranul da fisei `key` cu id-ul inregistrarii, fara versiune.
 */
export function useMergedForm<I extends FieldValues, O>(
  form: UseFormReturn<I, unknown, O>,
  server: I,
  version: string | null,
  editable: boolean,
  unseen: readonly string[] = noFields,
  scope: DiscardScope = 'form',
) {
  const { markClean } = useUnsavedChanges(editable && form.formState.isDirty, scope);
  const text = JSON.stringify(server);
  const state = useRef<Read>({ seen: text, seenVersion: version, base: text, version, own: null, conflicts: {}, editable });

  useEffect(() => {
    const read = state.current;
    if (read.seen === text && read.seenVersion === version && read.editable === editable) {
      return;
    }
    if (!editable) {
      form.reset(server);
      state.current = { seen: text, seenVersion: version, base: text, version, own: null, conflicts: {}, editable };
      return;
    }
    if (read.seen === text && read.seenVersion === version) {
      state.current = { ...read, editable };
      return;
    }
    const typed = byPath(form.getValues());
    const before = byPath(JSON.parse(read.base) as Values);
    // La versiunea propriei salvari sau actiuni, diferentele sunt valorile curatate de server, nu modificarea altcuiva.
    const isOwn = version !== null && (version === read.version || version === read.own);
    const kept: Record<string, unknown> = {};
    const conflicts: Record<string, string | null> = {};
    for (const [path, value] of Object.entries(byPath(server))) {
      if (same(typed[path], before[path]) || same(typed[path], value)) {
        continue;
      }
      kept[path] = typed[path];
      if (path in read.conflicts) {
        conflicts[path] = read.conflicts[path] ?? null;
      } else if (!isOwn && (unseen.includes(path) || !same(value, before[path]))) {
        conflicts[path] = read.version;
      }
    }
    // Intai valorile (listele se redeseneaza numai asa), apoi datele citite ca punct de plecare: ramane modificat numai ce s-a scris.
    form.reset(withPaths(server, kept) as I);
    if (Object.keys(kept).length > 0) {
      form.reset(server, { keepValues: true });
    }
    state.current = { seen: text, seenVersion: version, base: text, version, own: null, conflicts, editable };
  }, [editable, form, server, text, unseen, version]);

  return {
    /** Valorile de la care pornesc modificarile: ultimele citite sau salvate de aici. */
    base: (): I => JSON.parse(state.current.base) as I,
    version: (): string | null => {
      const { base, conflicts, version: current } = state.current;
      const typed = byPath(form.getValues());
      const before = byPath(JSON.parse(base) as Values);
      const first = Object.entries(conflicts).find(([path]) => !same(typed[path], before[path]));
      return first === undefined ? current : first[1];
    },
    /** `kept` = valorile ramase in formular, cand serverul nu le aplica pe loc pe toate cele trimise. */
    saved: (newVersion: string | null, kept: I = form.getValues()) => {
      const sent = JSON.stringify(kept);
      state.current = { ...state.current, base: sent, version: newVersion, own: null, conflicts: {} };
      form.reset(JSON.parse(sent) as DefaultValues<I>);
      markClean();
    },
    acted: (newVersion: string) => {
      state.current = { ...state.current, own: newVersion };
    },
    cancel: () => {
      state.current = { ...state.current, conflicts: {} };
      form.reset(JSON.parse(state.current.base) as DefaultValues<I>);
      markClean();
    },
  };
}

/**
 * Salvarea unui formular React Hook Form (UI-11): prin `useServerAction`, cu erorile serverului pe campurile lor, restul in banner si o
 * notificare. `onDone` ruleaza dupa raspunsul reusit, inaintea recitirii; functia intoarce raspunsul numai la reusita.
 */
export function useFormSave<I extends FieldValues, O>(
  form: UseFormReturn<I, unknown, O>,
  fields: readonly string[],
  queryKeys: readonly QueryKey[],
  /** Erorile serverului aduse pe numele campurilor din formular. */
  remap: (error: unknown) => unknown = (error) => error,
  /** Randul deschis in formularul unui tab: eroarea celui dinainte nu ramane peste el. */
  opened?: unknown,
) {
  const { error, setError, run } = useServerAction(...queryKeys);
  const [shown, setShown] = useState(opened);
  if (opened !== shown) {
    // Ajustare la randare (UI-19): formularul gol sau alt rand porneste fara eroare.
    setShown(opened);
    setError(undefined);
  }
  const { notify } = useNotifier();
  const refuse = (e: unknown) => {
    const message = applyServerErrors(remap(e), form.setError, fields);
    setError(message);
    notify(message ?? t('common.notSaved'), 'error');
  };
  /** `message`: textul reușitei când spune mai mult decât „Salvat” (avertizările serverului). */
  const send = async <R>(work: () => Promise<R>, onDone: (saved: R) => void, message?: (saved: R) => string): Promise<R | undefined> => {
    let saved: R | undefined;
    const done = await run(
      async () => {
        try {
          saved = await work();
          return saved;
        } catch (e) {
          refuse(e);
          return false;
        }
      },
      message ?? 'common.saved',
      onDone,
    );
    return done === true ? saved : undefined;
  };
  /** Formularul are campuri gresite, deci nu pleaca. */
  const invalid = () => notify(t('common.notSaved'), 'error');
  return { error, setError, send, invalid, refuse };
}

interface Row {
  readonly id?: number | null;
  readonly rowVersion?: string | null;
}
const versioned = (row: Row | 'new'): Row => (row === 'new' ? {} : { id: row.id ?? null, rowVersion: row.rowVersion ?? null });

/**
 * Randul deschis in formularul de sub lista unui tab. Alt rand sau „adauga” intreaba numai de formularul acestui tab (`scope`, data si
 * garzii lui), nu si de ce e inceput in restul fisei. `open` isi pastreaza referinta: lista Syncfusion nu se redeseneaza la fiecare alegere.
 * Fara drept (`canManage` false: dreptul pierdut, firma dezactivata) randul nu se deschide, iar cel deschis se inchide.
 */
export function useOpenRow<T extends Row>(scope: DiscardScope, canManage = true) {
  const [selected, setSelected] = useState<T | 'new' | undefined>();
  const shown = useRef<T | 'new' | undefined>(undefined);
  const show = useCallback((next: T | 'new' | undefined) => {
    shown.current = next;
    setSelected(next);
  }, []);
  if (!canManage && selected !== undefined) {
    // Ajustare la randare (UI-19): formularul nu se mai poate salva, deci nu mai are ce păzi.
    setSelected(undefined);
  }
  useLayoutEffect(() => {
    shown.current = selected;
  }, [selected]);
  const open = useCallback(
    (next: T | 'new') => {
      if (canManage) {
        openRecord(shown.current === undefined ? undefined : versioned(shown.current), versioned(next), () => show(next), scope);
      }
    },
    [canManage, scope, show],
  );
  const close = useCallback(() => show(undefined), [show]);
  return { selected, row: selected === 'new' ? undefined : selected, open, close };
}

interface Saved {
  readonly id: number;
  readonly rowVersion: string;
}

interface RecordFormOptions<TInput extends FieldValues, TOutput> {
  /** Valorile inregistrarii citite sau cele de pornire ale uneia noi. */
  readonly values: TInput;
  /** Versiunea citita; null la o inregistrare noua. */
  readonly version: string | null;
  readonly resolver: Resolver<TInput, unknown, TOutput>;
  readonly queryKeys: readonly QueryKey[];
  readonly canEdit?: boolean;
  /** Modificari tinute in afara formularului (data de la care se aplica). */
  readonly hasMore?: boolean;
}

/** Formularul unei fise care ramane pe ecran dupa salvare: `useMergedForm` si `useFormSave` impreuna. */
export function useRecordForm<TInput extends FieldValues, TOutput>({
  values,
  version,
  resolver,
  queryKeys,
  canEdit = true,
  hasMore = false,
}: RecordFormOptions<TInput, TOutput>) {
  const form = useForm<TInput, unknown, TOutput>({ resolver, defaultValues: values as DefaultValues<TInput> });
  const merged = useMergedForm(form, values, version, canEdit);
  const { markClean } = useUnsavedChanges(canEdit && hasMore);
  const { error, setError, send, invalid } = useFormSave(form, Object.keys(values), queryKeys);

  /** `after` ruleaza dupa recitire (navigarea spre inregistrarea salvata). */
  const submitWith = (
    work: (values: TOutput, version: string | null) => Promise<Saved>,
    { after, kept }: { readonly after?: (saved: Saved) => void; readonly kept?: (sent: TInput, before: TInput) => TInput } = {},
  ) =>
    form.handleSubmit(async (output) => {
      const saved = await send(
        () => work(output, merged.version()),
        (result) => {
          merged.saved(result.rowVersion, kept?.(form.getValues(), merged.base()));
          markClean();
        },
      );
      if (saved !== undefined) {
        after?.(saved);
      }
    }, invalid);
  const reset = () => {
    merged.cancel();
    setError(undefined);
  };
  /** „Anulează” al unei inregistrari noi pleaca de pe formular: e o renuntare voita, deci nu intreaba. */
  const leaving = (go: () => void) => () => {
    merged.cancel();
    markClean();
    go();
  };
  return { form, error, submitWith, reset, leaving, isSubmitting: form.formState.isSubmitting };
}

interface RowFormOptions<T, TInput extends FieldValues, TOutput> {
  /** Raza garzii: alt rand din aceeasi lista intreaba numai de formularul acesta, nu si de celelalte ale fisei. */
  readonly scope: DiscardScope;
  readonly valuesOf: (record: T | undefined) => TInput;
  readonly resolver: Resolver<TInput, unknown, TOutput>;
  readonly queryKeys: readonly QueryKey[];
  readonly canManage: boolean;
}

/**
 * Formularul unui rand din lista unei fise (conturi, adrese, contacte, asociati): se deschide la alegerea randului sau la „Adaugă”, se
 * inchide dupa salvare. Ramane pe versiunea de la deschidere, deci modificarea altcuiva e refuzata de server, nu suprascrisa.
 */
export function useRowForm<T extends Saved, TInput extends FieldValues, TOutput>({
  scope,
  valuesOf,
  resolver,
  queryKeys,
  canManage,
}: RowFormOptions<T, TInput, TOutput>) {
  const { selected, row: record, open, close } = useOpenRow<T>(scope, canManage);
  const values = valuesOf(record);
  const form = useForm<TInput, unknown, TOutput>({ resolver, defaultValues: values as DefaultValues<TInput> });
  useFormReset(form, values, [selected]);
  const { markClean } = useUnsavedChanges(selected !== undefined && form.formState.isDirty, scope);
  const { error, send, invalid } = useFormSave(form, Object.keys(values), queryKeys, undefined, selected);
  const submitWith = (work: (values: TOutput) => Promise<Saved>) =>
    form.handleSubmit(async (output) => {
      await send(
        () => work(output),
        () => {
          markClean();
          close();
        },
      );
    }, invalid);
  return { isOpen: selected !== undefined, record, form, error, open, close, submitWith, isSubmitting: form.formState.isSubmitting };
}
