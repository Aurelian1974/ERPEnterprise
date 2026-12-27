import { act, fireEvent, render, screen } from '@testing-library/react';
import { useState, useSyncExternalStore } from 'react';
import { afterEach, describe, expect, it } from 'vitest';
import { unsavedChanges, useUnsavedChanges } from './UnsavedChanges';
import { useGuardedSelection } from './useGuardedSelection';

// Lista ținută într-un depozit pe care testul îl schimbă sincron, ca schimbarea ei și o tastă să ajungă în aceeași randare.
let rows: readonly number[] = [];
const listeners = new Set<() => void>();
const subscribe = (listener: () => void) => {
  listeners.add(listener);
  return () => listeners.delete(listener);
};
const setKeys = (next: readonly number[]) => {
  rows = next;
  for (const listener of listeners) listener();
};

function Form({ onSaved }: { onSaved: () => void }) {
  const [value, setValue] = useState('');
  const guard = useUnsavedChanges(value !== '');
  return (
    <>
      <input aria-label="camp" value={value} onChange={(e) => setValue(e.target.value)} />
      <button
        type="button"
        onClick={() => {
          // Ca formularele reale: curat imediat după salvare, apoi reîncărcarea listei, abia apoi selecția.
          guard.markClean();
          void reloaded.then(onSaved);
        }}
      >
        salvează
      </button>
    </>
  );
}

/** Reîncărcarea listei de după salvare; testul o încheie când vrea. */
let reloaded: Promise<void> = Promise.resolve();

function Screen() {
  const keys = useSyncExternalStore(subscribe, () => rows);
  const { selected, current, select, reset, set } = useGuardedSelection<number, 'new'>(keys, ['new']);
  seen.push(selected === 'new' ? 'nou' : String(current));
  return (
    <>
      {keys.map((k) => (
        <button key={k} type="button" onClick={() => void select(k)}>
          rând {k}
        </button>
      ))}
      <button type="button" onClick={() => void select('new')}>
        adaugă
      </button>
      <button type="button" onClick={reset}>
        filtru
      </button>
      <button
        type="button"
        onClick={() => {
          // Ștergerea fișei deschise: rândul iese din listă, apoi selecția se golește fără întrebare.
          setKeys(keys.filter((k) => k !== current));
          set(undefined);
        }}
      >
        șterge
      </button>
      <output>{selected === 'new' ? 'nou' : String(current)}</output>
      {(selected === 'new' || current !== undefined) && <Form key={selected === 'new' ? 'new' : current} onSaved={() => set(current)} />}
    </>
  );
}

/** Fișele arătate, în ordinea randărilor. */
let seen: string[] = [];
const shown = () => screen.getByRole('status').textContent;
const field = () => screen.getByLabelText<HTMLInputElement>('camp');
const type = (text: string) => fireEvent.change(field(), { target: { value: text } });
const answer = (discard: boolean) =>
  act(async () => {
    unsavedChanges.answer(discard);
    await Promise.resolve();
  });

describe('useGuardedSelection (UI-12, UI-18)', () => {
  afterEach(() => unsavedChanges.clear());

  it('ștergerea fișei deschise implicit, cu modificări nesalvate, o închide și deschide primul rând rămas', () => {
    setKeys([1, 2]);
    render(<Screen />);
    type('text');
    fireEvent.click(screen.getByText('șterge'));
    expect([shown(), field().value]).toEqual(['2', '']);
  });

  it('la renunțare se deschide direct rândul ales, nu întâi primul rând; alegerea cerută de două ori întreabă o dată', async () => {
    setKeys([1, 2, 3]);
    render(<Screen />);
    type('text');
    act(() => setKeys([2, 3]));
    seen = [];
    fireEvent.click(screen.getByText('rând 3'));
    fireEvent.click(screen.getByText('rând 3'));
    expect(unsavedChanges.isAsking()).toBe(true);
    await answer(true);
    expect(shown()).toBe('3');
    expect(seen).not.toContain('2');
    expect(unsavedChanges.isAsking()).toBe(false);
  });

  it('deschide primul rând din prima randare și îl ține deschis când alt rând ajunge primul', () => {
    setKeys([1, 2]);
    seen = [];
    render(<Screen />);
    // Prima randare arată deja primul rând, nu un cadru fără fișă.
    expect(seen[0]).toBe('1');
    expect(shown()).toBe('1');
    act(() => setKeys([5, 1, 2]));
    expect(shown()).toBe('1');
    // Rândul deschis iese din listă: fără modificări nesalvate, fișa trece pe primul rând.
    act(() => setKeys([5, 2]));
    expect(shown()).toBe('5');
  });

  it('fișa cu modificări nesalvate rămâne deschisă când rândul ei iese din listă, chiar în aceeași randare cu prima tastă', () => {
    setKeys([1, 2]);
    render(<Screen />);
    act(() => {
      setKeys([2]);
      type('text');
    });
    expect([shown(), field().value]).toEqual(['1', 'text']);
    // Fișa rămâne aleasă și fără modificări, până la schimbarea filtrului.
    type('');
    expect(shown()).toBe('1');
    fireEvent.click(screen.getByText('filtru'));
    expect(shown()).toBe('2');
  });

  it('salvarea fișei implicite ieșite din listă nu arată altă fișă cât se reîncarcă lista', async () => {
    setKeys([1, 2]);
    render(<Screen />);
    type('text');
    act(() => setKeys([2]));
    const reload = { finish: (): void => undefined };
    reloaded = new Promise<void>((resolve) => {
      reload.finish = resolve;
    });
    seen = [];
    fireEvent.click(screen.getByText('salvează'));
    expect(shown()).toBe('1');
    await act(async () => {
      reload.finish();
      await reloaded;
    });
    expect(shown()).toBe('1');
    expect(seen).not.toContain('2');
  });

  it('salvarea care scoate din listă rândul implicit nu arată altă fișă', async () => {
    setKeys([1, 2]);
    render(<Screen />);
    type('text');
    reloaded = Promise.resolve();
    seen = [];
    await act(async () => {
      fireEvent.click(screen.getByText('salvează'));
      // Lista recitită ajunge înaintea selecției pusă de ecran după salvare.
      setKeys([2]);
      await reloaded;
    });
    expect(shown()).toBe('1');
    expect(seen).not.toContain('2');
  });

  it('alegerea altui rând sau a modului special întreabă înainte să piardă modificările', async () => {
    setKeys([1, 2]);
    render(<Screen />);
    type('text');
    fireEvent.click(screen.getByText('rând 2'));
    expect(unsavedChanges.isAsking()).toBe(true);
    await answer(false);
    expect([shown(), field().value]).toEqual(['1', 'text']);

    fireEvent.click(screen.getByText('adaugă'));
    await answer(true);
    expect([shown(), field().value]).toEqual(['nou', '']);

    // Același rând ales din nou nu întreabă.
    type('altceva');
    fireEvent.click(screen.getByText('adaugă'));
    expect(unsavedChanges.isAsking()).toBe(false);
  });

  it('schimbarea filtrului readuce fișa pe primul rând numai fără modificări nesalvate', async () => {
    setKeys([1, 2]);
    render(<Screen />);
    fireEvent.click(screen.getByText('rând 2'));
    await act(async () => {
      await Promise.resolve();
    });
    expect(shown()).toBe('2');
    fireEvent.click(screen.getByText('filtru'));
    expect(shown()).toBe('1');

    type('text');
    act(() => setKeys([7, 8]));
    fireEvent.click(screen.getByText('filtru'));
    expect([shown(), field().value]).toEqual(['1', 'text']);
  });
});
