import { act, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { MemoryRouter } from 'react-router';
import { afterAll, beforeEach, describe, expect, it, vi } from 'vitest';
import { ambiguousNumberMessage } from '../format/typedNumber';
import { notifierMock } from '../testing/formHarness';
import { unsavedChanges } from './UnsavedChanges';
import { useErrorStop } from './useErrorStop';
import { useExclusive } from './useExclusive';
import { WorkArea } from './WorkArea';

// O scriere ambiguă („1.500”) se explică la ieșirea din câmp, iar cât e pe ecran nicio scriere nu pleacă (R239).

vi.mock('./Notifier', async () => (await import('../testing/formHarness')).notifierMock);
const notify = vi.spyOn(notifierMock.useNotifier(), 'notify');
const save = vi.fn(() => Promise.resolve());
const report = vi.fn(() => Promise.resolve());

function Fields({ locked = false }: { readonly locked?: boolean }) {
  const exclusive = useExclusive();
  const reading = useExclusive({ blocksScreen: false });
  const stopped = useErrorStop();
  const [checked, setChecked] = useState(false);
  const [editing, setEditing] = useState(true);
  return (
    <>
      <input aria-label="cantitate" className="num" defaultValue="" disabled={locked} />
      <input aria-label="preț" inputMode="decimal" defaultValue="" />
      <input aria-label="an" className="num" type="number" defaultValue="" />
      <input aria-label="cod" defaultValue="" />
      {editing && <input aria-label="procent" inputMode="decimal" aria-invalid={checked} defaultValue="" />}
      <div hidden>
        <input aria-label="ascuns" inputMode="decimal" defaultValue="" />
      </div>
      <button
        type="button"
        onClick={() => {
          setChecked(true);
          stopped(true);
        }}
      >
        Verifică singur
      </button>
      <button type="button">Adaugă linie</button>
      <button type="button" onClick={() => setEditing(false)}>
        Anulează
      </button>
      <button type="button" role="tab">
        Alt tab
      </button>
      <button type="button" onClick={() => void exclusive(save)()}>
        Salvează
      </button>
      <button
        type="button"
        onClick={() =>
          unsavedChanges.whenDiscarded(() => {
            setEditing(false);
            void exclusive(save)();
            void exclusive(save)();
          })
        }
      >
        Anulează documentul
      </button>
      <button type="button" onClick={() => void exclusive(save, 'confirmed')()}>
        Șterge ciorna
      </button>
      <button type="button" onClick={() => void reading(report)()}>
        Raport
      </button>
    </>
  );
}
const show = (locked?: boolean) =>
  render(
    <MemoryRouter>
      <WorkArea>
        <Fields {...(locked === undefined ? {} : { locked })} />
      </WorkArea>
    </MemoryRouter>,
  );
const field = (name: string) => screen.getByLabelText(name);
const write = (name: string, value: string) => fireEvent.change(field(name), { target: { value } });
const click = (name: string) =>
  act(async () => {
    fireEvent.click(screen.getByRole('button', { name }));
    await Promise.resolve();
  });
const message = ambiguousNumberMessage('1.500');
/** Clicul adevărat pe un buton: apăsare, ieșirea din câmp, ridicare, clic; explicația vine după el. */
const mouseClick = (from: string, button: HTMLElement) =>
  act(async () => {
    fireEvent.pointerDown(button);
    fireEvent.focusOut(field(from), { relatedTarget: button });
    fireEvent.pointerUp(button);
    fireEvent.click(button);
    await new Promise((done) => setTimeout(done, 5));
  });
const button = (name: string) => screen.getByRole('button', { name });

describe('numerele ambigue de pe ecran', () => {
  const clock = vi.spyOn(performance, 'now');
  let now = 0;
  beforeEach(() => {
    vi.clearAllMocks();
    clock.mockImplementation(() => now);
  });
  afterAll(() => clock.mockRestore());
  /** Trece timpul cât notificarea de la ieșirea din câmp dispare. */
  const later = () => {
    now += 7000;
  };

  it.each(['cantitate', 'preț'])('„%s” ambiguu oprește scrierea, primește focusul și spune cum se scrie', async (name) => {
    show();
    write(name, '1.500');
    await click('Salvează');
    expect(save).not.toHaveBeenCalled();
    expect(field(name)).toHaveFocus();
    expect(notify).toHaveBeenCalledExactlyOnceWith(message, 'error');
    write(name, '1500');
    await click('Salvează');
    expect(save).toHaveBeenCalledTimes(1);
  });

  it('un text care nu e număr și o citire nu se opresc aici', async () => {
    show();
    write('cod', '1.500');
    await click('Salvează');
    expect(save).toHaveBeenCalledTimes(1);
    write('cantitate', '1.500');
    await click('Raport');
    expect(report).toHaveBeenCalledTimes(1);
    expect(notify).not.toHaveBeenCalled();
  });

  it('un câmp blocat nu oprește nimic: utilizatorul nu îl poate corecta', async () => {
    const { rerender } = show();
    write('cantitate', '1.500');
    rerender(
      <MemoryRouter>
        <WorkArea>
          <Fields locked />
        </WorkArea>
      </MemoryRouter>,
    );
    await click('Salvează');
    expect(save).toHaveBeenCalledTimes(1);
  });

  it('un câmp dintr-un tab ascuns nu oprește salvarea celui de pe ecran', async () => {
    show();
    write('ascuns', '1.500');
    await click('Salvează');
    expect(save).toHaveBeenCalledTimes(1);
  });

  it.each(['preț', 'Salvează'])('ieșirea din câmp cu tastatura, spre „%s”, explică imediat scrierea', (target) => {
    show();
    write('cantitate', '1.500');
    fireEvent.focusOut(field('cantitate'), { relatedTarget: target === 'preț' ? field(target) : button(target) });
    expect(notify).toHaveBeenCalledExactlyOnceWith(message, 'error');
    write('cantitate', '1.500,25');
    fireEvent.focusOut(field('cantitate'));
    expect(notify).toHaveBeenCalledTimes(1);
  });

  it('clicul pe salvare spune o singură dată scrierea', async () => {
    show();
    write('cantitate', '1.500');
    await mouseClick('cantitate', button('Salvează'));
    expect(save).not.toHaveBeenCalled();
    expect(field('cantitate')).toHaveFocus();
    expect(notify).toHaveBeenCalledExactlyOnceWith(message, 'error');
  });

  it('un formular care își verifică singur câmpurile arată scrierea și duce focusul în câmpul marcat', async () => {
    show();
    write('procent', '1.500');
    await mouseClick('procent', button('Verifică singur'));
    expect(field('procent')).toHaveFocus();
    expect(notify).toHaveBeenCalledExactlyOnceWith(message, 'error');
  });

  it('salvarea unui astfel de formular, după ce câmpul a fost părăsit, arată din nou scrierea și întoarce focusul', async () => {
    show();
    write('procent', '1.500');
    fireEvent.focusOut(field('procent'), { relatedTarget: field('preț') });
    expect(notify).toHaveBeenCalledTimes(1);
    later();
    await mouseClick('preț', button('Verifică singur'));
    expect(field('procent')).toHaveFocus();
    expect(notify).toHaveBeenCalledTimes(2);
  });

  it('revenirea în câmp explică din nou scrierea', () => {
    show();
    write('cantitate', '1.500');
    fireEvent.focusOut(field('cantitate'), { relatedTarget: field('preț') });
    later();
    fireEvent.focusIn(field('cantitate'));
    expect(notify).toHaveBeenCalledTimes(2);
    fireEvent.focusIn(field('preț'));
    expect(notify).toHaveBeenCalledTimes(2);
  });

  it('un buton care nu salvează nu întoarce focusul în câmpul marcat greșit', async () => {
    show();
    write('procent', '1.500');
    await mouseClick('procent', button('Verifică singur'));
    act(() => button('Adaugă linie').focus());
    later();
    await mouseClick('procent', button('Adaugă linie'));
    expect(button('Adaugă linie')).toHaveFocus();
  });

  it('„Anulează” scoate câmpul, deci nu mai e nimic de explicat', async () => {
    show();
    write('procent', '1.500');
    await mouseClick('procent', button('Anulează'));
    expect(screen.queryByLabelText('procent')).toBeNull();
    expect(notify).not.toHaveBeenCalled();
  });

  /** Confirmarea „Renunț la modificări”: acțiunea pornește înaintea redesenării. */
  const discard = async () => {
    act(() => unsavedChanges.set('fișa', true));
    await click('Anulează documentul');
    // Ca la clicul adevărat: React desenează după acțiune, înaintea temporizatoarelor (un singur `act` ar amâna desenarea până la sfârșitul lui).
    await act(async () => {
      unsavedChanges.answer(true);
      await Promise.resolve();
    });
    await act(() => new Promise((done) => setTimeout(done, 5)));
  };

  it('scrierea la care s-a renunțat nu oprește acțiunea confirmată, care pleacă o singură dată', async () => {
    show();
    write('procent', '1.500');
    await discard();
    expect(save).toHaveBeenCalledTimes(1);
    expect(notify).not.toHaveBeenCalled();
  });

  it('scrierea rămasă pe ecran după renunțare oprește și acțiunea confirmată; corectată, acțiunea pleacă', async () => {
    show();
    write('cantitate', '1.500');
    await discard();
    expect(save).not.toHaveBeenCalled();
    expect(field('cantitate')).toHaveFocus();
    expect(notify).toHaveBeenCalledExactlyOnceWith(message, 'error');
    write('cantitate', '1500');
    await click('Salvează');
    expect(save).toHaveBeenCalledTimes(1);
  });

  it('ștergerea ciornei pleacă direct din câmpul ambiguu, fără să explice o scriere care dispare', async () => {
    show();
    write('cantitate', '1.500');
    await mouseClick('cantitate', button('Șterge ciorna'));
    expect(save).toHaveBeenCalledTimes(1);
    expect(notify).not.toHaveBeenCalled();
    await mouseClick('cantitate', button('Salvează'));
    expect(notify).toHaveBeenCalledExactlyOnceWith(message, 'error');
  });

  it('trecerea la alt tab explică imediat scrierea: câmpul iese din pagină cu ea', () => {
    show();
    write('cantitate', '1.500');
    const tab = screen.getByRole('tab', { name: 'Alt tab' });
    fireEvent.pointerDown(tab);
    fireEvent.focusOut(field('cantitate'), { relatedTarget: tab });
    expect(notify).toHaveBeenCalledExactlyOnceWith(message, 'error');
  });
});
