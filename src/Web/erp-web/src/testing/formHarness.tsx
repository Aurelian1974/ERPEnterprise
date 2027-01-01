import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import type { ReactElement } from 'react';
import { Controller, get, type Control, type FieldPath, type FieldValues } from 'react-hook-form';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { afterEach, expect } from 'vitest';
import { t } from '../i18n';
import { ApiError } from '../api/problem';
import { emptyLike } from '../components/forms';
import { screenLock } from '../components/screenLock';
import { ReloadError } from '../components/ReloadError';
import { unsavedChanges, UnsavedChangesGuard } from '../components/UnsavedChanges';

/**
 * Ajutoarele testelor care verifica garda modificarilor nesalvate (UI-18) pe ecrane intregi. Fisierul de test isi declara
 * singur `vi.mock` (se ridica deasupra importurilor), cu fabricile de aici:
 *
 *   vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
 *   vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
 *   vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
 *   vi.mock('../components/Field', async (original) => ({ ...(await original<object>()), ...(await import('../testing/formHarness')).fieldMock }));
 *   vi.mock('../components/SearchSelectField', async () => (await import('../testing/formHarness')).searchSelectMock);
 */

type Answer = unknown;

/**
 * Raspunsurile citirilor, pe calea din OpenAPI; o cale fara raspuns primeste o lista goala. O functie primeste parametrii cererii
 * si poate intarzia raspunsul (promisiune) sau poate arunca (citire esuata).
 */
let reads: Readonly<Record<string, Answer>> = {};
/** Raspunsul scrierilor, pe calea din OpenAPI; o functie poate intarzia raspunsul (promisiune). */
let failing = false;
let writeAnswers: Readonly<Record<string, Answer>> = {};
const savedAnswer = { id: 900, rowVersion: 'NOU' };
/** Scrierile trimise, ca `POST /cale`. */
export const writes: { readonly call: string; readonly body: unknown }[] = [];

const answer = (data: unknown) => ({ data, response: new Response(null, { status: 200 }) });
const read = async (path: string, init?: unknown) => {
  const found = path in reads ? reads[path] : [];
  return answer(typeof found === 'function' ? await (found as (init: unknown) => unknown)(init) : found);
};
/** Scrierile trimise fara `useExclusive`: cat raspunde serverul, ecranul ar primi modificari pe care raspunsul le sterge (UI-18). */
const unlocked: string[] = [];
afterEach(() => {
  expect(unlocked.splice(0), 'scrieri fără useExclusive').toEqual([]);
});
/** Răspunsul dat ca funcție primește cererea întreagă, cu parametrii din adresă. */
const write = (method: string) => async (path: string, init?: { body?: unknown; signal?: AbortSignal; params?: unknown }) => {
  writes.push({ call: `${method} ${path}`, body: init?.body });
  // Previzualizarile (usePreview) trimit un semnal de abandon si nu salveaza nimic.
  if (!screenLock.isLocked() && init?.signal === undefined) {
    unlocked.push(`${method} ${path}`);
  }
  if (failing) {
    return { error: { detail: 'Refuzat de server.' }, response: new Response(null, { status: 409 }) };
  }
  const found = path in writeAnswers ? writeAnswers[path] : savedAnswer;
  return answer(typeof found === 'function' ? await (found as (init: unknown) => unknown)(init) : found);
};

export const clientMock = { api: { GET: read, POST: write('POST'), PUT: write('PUT'), DELETE: write('DELETE'), PATCH: write('PATCH') } };

/** Articolul și unitățile citite de `UomSelect`: orice articol are UM de bază BUC (1) și, în set, CUT (2); KG (3) e în afara setului. */
export const itemReads = {
  '/api/core/items/{id}': (init: { params: { path: { id: number } } }) => ({ id: init.params.path.id, baseUomId: 1, uomSetId: 4, uoms: [] }),
  '/api/core/items/lookups': {
    units: [
      { id: 1, code: 'BUC', name: 'Bucată', isActive: true },
      { id: 2, code: 'CUT', name: 'Cutie', isActive: true },
      { id: 3, code: 'KG', name: 'Kilogram', isActive: true },
    ],
    uomSets: [{ id: 4, code: 'S', lines: [{ uomId: 1 }, { uomId: 2 }] }],
  },
};

const notifier = { notify: () => undefined };
export const notifierMock = { useNotifier: () => notifier };

/** Campul de data ca o caseta de text obisnuita (DatePicker-ul Syncfusion nu se poate completa in jsdom). */
export const dateInputMock = {
  DateInput: ({ value, onChange, ...rest }: { value: string; onChange: (value: string) => void; 'aria-label'?: string; disabled?: boolean }) => (
    <input value={value} disabled={rest.disabled} aria-label={rest['aria-label'] ?? 'data'} onChange={(e) => onChange(e.target.value)} />
  ),
};

/** Alegerea cautata pe server: id-ul scris direct. */
export const searchSelectMock = {
  SearchSelectField: <T extends FieldValues>({ control, name, label }: { control: Control<T>; name: FieldPath<T>; label: string }) => (
    <Controller
      control={control}
      name={name}
      render={({ field }) => (
        <input aria-label={label} value={field.value ?? ''} onChange={(e) => field.onChange(e.target.value === '' ? null : Number(e.target.value))} />
      )}
    />
  ),
};

type NativeField<T extends FieldValues> = {
  control: Control<T>;
  name: FieldPath<T>;
  label: string;
  numeric?: boolean;
  options?: readonly { value: string; text: string }[];
};
const nativeField = <T extends FieldValues>({ control, name, label, numeric }: NativeField<T>) => (
  <Controller
    control={control}
    name={name}
    render={({ field, fieldState, formState }) => (
      <input
        aria-label={label}
        aria-invalid={fieldState.invalid}
        value={field.value ?? ''}
        onChange={(e) => field.onChange(numeric === true ? Number(e.target.value) : emptyLike(e.target.value, get(formState.defaultValues, name)))}
      />
    )}
  />
);
/** Caseta de text pastreaza textul scris si cand e numerica (`numeric` acolo numai o marcheaza); numai lista alege un numar. */
const nativeText = <T extends FieldValues>(props: NativeField<T>) => nativeField({ ...props, numeric: false });
/** Campurile comune legate de React Hook Form, ca o caseta obisnuita. */
export const fieldMock = { TextField: nativeText, SelectField: nativeField, DateField: nativeField };

interface Screen {
  readonly reads: Readonly<Record<string, Answer>>;
  readonly permissions?: readonly string[];
  /** Ruta ecranului si adresa deschisa, pentru ecranele cu parametri. */
  readonly path?: string;
  readonly at?: string;
  readonly writes?: Readonly<Record<string, Answer>>;
}

/** Drepturile scoase din cele date de teste ecranelor lor (`expectGated`). */
let denied: string | null = null;

/** Afiseaza ecranul in cadrul aplicatiei: utilizatorul in Outlet, garda montata, inca un ecran la `/alt-ecran`. */
export function showScreen(element: ReactElement, screenOf: Screen) {
  unsavedChanges.clear();
  reads = screenOf.reads;
  writeAnswers = screenOf.writes ?? {};
  // Cheia cu metoda („POST /cale”) nu s-ar potrivi niciodata, iar testul ar primi pe tacute raspunsul implicit.
  expect(
    Object.keys(writeAnswers).filter((path) => !path.startsWith('/')),
    'răspunsurile scrierilor se dau pe cale, fără metodă',
  ).toEqual([]);
  failing = false;
  writes.length = 0;
  const user = { companyId: 1, permissions: (screenOf.permissions ?? []).filter((p) => p !== denied), modules: [], nodes: [] };
  const router = createMemoryRouter(
    [
      {
        element: (
          <>
            <UnsavedChangesGuard />
            <ReloadError />
            <Outlet context={user} />
          </>
        ),
        children: [
          { path: screenOf.path ?? '/', element },
          { path: '*', element: <h1>Alt ecran</h1> },
        ],
      },
    ],
    { initialEntries: [screenOf.at ?? screenOf.path ?? '/'] },
  );
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const view = render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return { ...view, router, client };
}

/**
 * Refuzul unui rând, cum îl dă serverul: mesajele pe calea câmpului, cu poziția rândului din cerere (R260). Răspuns pentru `writes`:
 * `refusedRow({ 'lines[0].qty': 'Linia 1: Cantitatea: de completat.' })`.
 */
export const refusedRow = (errors: Readonly<Record<string, string>>) => () => {
  throw new ApiError(400, { errors: Object.fromEntries(Object.entries(errors).map(([field, message]) => [field, [message]])) });
};

export const failWrites = (fail: boolean) => {
  failing = fail;
};

/** Alte raspunsuri pentru citirile urmatoare (dupa `client.invalidateQueries()`). */
export const changeReads = (next: Readonly<Record<string, Answer>>) => {
  reads = { ...reads, ...next };
};

/** Recitirea, cu tot cu desenarea ei: React Query anunta ecranul abia dupa un `setTimeout(0)`, deci dupa ce se termina citirile. */
export const rereadAll = (client: QueryClient) =>
  act(async () => {
    await client.invalidateQueries();
    await new Promise((resolve) => setTimeout(resolve, 0));
  });

/**
 * Dupa apasarea lui „Salveaza”: cat se asteapta raspunsul sau recitirea tinuta pe loc (`held`), ecranul ramane blocat, deci nu se poate
 * scrie in formular si nu se poate deschide altceva; dupa ele, se deblocheaza (UI-18). Efectul blocarii e in work-area-lock.spec.ts.
 */
export async function expectLockedUntil(open: () => Promise<void>) {
  await waitFor(() => expect(writes.length).toBeGreaterThan(0));
  await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
  expect(screenLock.isLocked()).toBe(true);
  await open();
  await waitFor(() => expect(screenLock.isLocked()).toBe(false));
}

/** O poarta pentru raspunsurile intarziate: `gate` se rezolva abia dupa `open()`, cu raspunsul obisnuit al unei salvari. */
export function held() {
  let release: () => void = () => undefined;
  const gate = new Promise<unknown>((resolve) => {
    release = () => resolve(savedAnswer);
  });
  const open = () =>
    act(async () => {
      release();
      await new Promise((resolve) => setTimeout(resolve, 20));
    });
  return { gate, open };
}

export const expectDirty = () => waitFor(() => expect(unsavedChanges.any()).toBe(true));
export const expectClean = () => waitFor(() => expect(unsavedChanges.any()).toBe(false));

/** Intrebarea deschisa e confirmata cu „Rămân” sau cu „Renunț”. */
export async function answerLeave(discard: boolean) {
  const dialog = await screen.findByRole('dialog', { name: t('unsaved.title') });
  const button = [...dialog.querySelectorAll('button')].find((b) => b.textContent === t(discard ? 'unsaved.discard' : 'unsaved.stay'));
  await act(async () => {
    button?.click();
    await Promise.resolve();
  });
}

export const noQuestion = () => expect(screen.queryByRole('dialog', { name: t('unsaved.title') })).toBeNull();

/** O salvare esuata pastreaza modificarile, iar una reusita le incheie. `save` apasa butonul formularului. */
export async function expectSaveCycle(save: () => Promise<void> | void) {
  await expectDirty();
  failWrites(true);
  await save();
  await waitFor(() => expect(writes.length).toBeGreaterThan(0));
  await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
  expect(unsavedChanges.any()).toBe(true);
  failWrites(false);
  await save();
  await expectClean();
}

/** Butonul sau legatura se vede; un camp se poate si completa. */
const offered = (name: string) =>
  (['button', 'link'] as const).some((role) => screen.queryAllByRole(role, { name }).length > 0) ||
  screen
    .queryAllByLabelText(name)
    .some((field) => field.matches('input:enabled, select:enabled, textarea:enabled') && field.closest('fieldset[disabled]') === null);

/**
 * Fiecare actiune apare numai cu dreptul ei (`UI-07`): cu toate drepturile testului se vad toate, iar fara unul lipsesc numai ale lui. `open`
 * deschide ecranul ca restul testelor lui; `gates` = numele actiunii (sau eticheta campului) si dreptul cerut de server.
 */
export async function expectGated(open: () => Promise<unknown>, gates: Readonly<Record<string, string>>): Promise<void> {
  const names = Object.keys(gates);
  for (const right of [null, ...new Set(Object.values(gates))]) {
    cleanup();
    denied = right;
    try {
      await open();
    } finally {
      denied = null;
    }
    const expected = names.filter((name) => gates[name] !== right);
    await waitFor(() => expect(names.filter(offered), `fără dreptul ${right ?? '(niciunul)'}`).toEqual(expected));
  }
}
