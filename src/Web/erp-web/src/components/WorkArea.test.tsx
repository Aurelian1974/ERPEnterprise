import { QueryClient, QueryClientProvider, useQuery, useQueryClient } from '@tanstack/react-query';
import { DropDownListComponent } from '@syncfusion/ej2-react-dropdowns';
import { Toast } from '@syncfusion/ej2-react-notifications';
import { DropDownButtonComponent } from '@syncfusion/ej2-react-splitbuttons';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { useEffect, useState } from 'react';
import { Link, MemoryRouter, Route, Routes } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { saveBlob } from '../api/download';
import { screenLock } from './screenLock';
import { useExclusive } from './useExclusive';
import { WorkArea } from './WorkArea';

/** Răspunsurile serverului, date de test: fiecare acțiune pornită așteaptă rezolvarea ei. */
let answers: ((ok: boolean) => void)[] = [];
const server = () =>
  new Promise<void>((resolve, reject) => {
    answers.push((ok) => (ok ? resolve() : reject(new Error('Refuzat'))));
  });
const answer = (index: number, ok = true) =>
  act(async () => {
    answers[index]?.(ok);
    await new Promise((resolve) => setTimeout(resolve, 5));
    // `useExclusive` ridică blocarea printr-un temporizator pornit după răspuns, care pe un calculator încărcat poate expira după cel de sus;
    // acesta, pornit ultimul și cu aceeași durată, vine sigur după el.
    await new Promise((resolve) => setTimeout(resolve, 0));
  });
const onKey = vi.fn();
const onMenuKey = vi.fn();

function Screen() {
  const save = useExclusive();
  const other = useExclusive();
  const report = useExclusive({ blocksScreen: false });
  const [state, setState] = useState('inițial');
  const [done, setDone] = useState(false);
  useEffect(() => {
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);
  const run = async () => {
    try {
      await server();
      setState('salvat');
    } catch {
      setState('refuzat');
    }
  };
  return (
    <>
      <p>{state}</p>
      <input aria-label="Denumire" />
      <button type="button" onClick={() => void save(run)()}>
        Salvează
      </button>
      <button type="button" onClick={() => void other(run)()}>
        Validează
      </button>
      <button type="button" onClick={() => void report(run)()}>
        Export
      </button>
      <div aria-label="Bifate">
        <button type="button" disabled={done} onClick={() => void save(() => run().then(() => setDone(true)))()}>
          Alocă
        </button>
      </div>
      <form key={state} aria-label="Ciornă">
        <input aria-label="Explicație" />
      </form>
    </>
  );
}

const show = () =>
  render(
    <MemoryRouter>
      <Link to="/alt" onKeyDown={onMenuKey}>
        Alt ecran
      </Link>
      <WorkArea>
        <Routes>
          <Route path="/" element={<Screen />} />
          <Route path="/alt" element={<p>Ecranul următor</p>} />
        </Routes>
      </WorkArea>
    </MemoryRouter>,
  );
const area = () => screen.getByRole('main', { hidden: true });
const press = (name: string) => fireEvent.click(screen.getByText(name));

beforeEach(() => {
  answers = [];
  onKey.mockClear();
  onMenuKey.mockClear();
});
afterEach(() => {
  screenLock.clear();
  vi.unstubAllGlobals();
});

describe('zona de lucru cât rulează o salvare (UI-18)', () => {
  it.each([
    [true, 'salvat'],
    [false, 'refuzat'],
  ])('e blocată până la răspuns (reușit: %s), apoi se poate scrie din nou', async (ok, text) => {
    show();
    expect(area()).not.toHaveAttribute('inert');
    press('Salvează');
    expect(area()).toHaveAttribute('inert');
    await answer(0, ok);
    expect(screen.getByText(text)).toBeInTheDocument();
    expect(area()).not.toHaveAttribute('inert');
  });

  it('rămâne blocată până la ultima dintre două acțiuni', async () => {
    show();
    press('Salvează');
    press('Validează');
    await answer(0);
    expect(area()).toHaveAttribute('inert');
    await answer(1);
    expect(area()).not.toHaveAttribute('inert');
  });

  it('exportul unui raport nu o blochează', async () => {
    show();
    press('Export');
    expect(area()).not.toHaveAttribute('inert');
    await answer(0);
  });

  it('tastele globale ale ecranului nu lucrează cât e blocată, nici cu focusul în meniu; ale meniului da', async () => {
    show();
    press('Salvează');
    fireEvent.keyDown(document.body, { key: 'F9' });
    expect(onKey).not.toHaveBeenCalled();
    fireEvent.keyDown(screen.getByText('Alt ecran'), { key: 'ArrowDown' });
    expect(onKey).not.toHaveBeenCalled();
    expect(onMenuKey).toHaveBeenCalledTimes(1);
    await answer(0);
    fireEvent.keyDown(document.body, { key: 'F9' });
    expect(onKey).toHaveBeenCalledTimes(1);
  });

  it('întoarce focusul la câmpul din care a pornit salvarea, dar nu îl ia din meniu', async () => {
    show();
    const name = screen.getByLabelText('Denumire');
    const menu = screen.getByText('Alt ecran');
    name.focus();
    press('Salvează');
    // Browserul scoate focusul dintr-o zonă blocată; jsdom nu o face singur.
    name.blur();
    await answer(0);
    expect(name).toHaveFocus();

    press('Salvează');
    menu.focus();
    await answer(1);
    expect(menu).toHaveFocus();
  });

  it.each([
    ['butonul rămas dezactivat', () => screen.getByText('Alocă'), () => screen.getByLabelText('Bifate')],
    ['formularul refăcut la versiunea nouă', () => screen.getByLabelText('Explicație'), () => screen.getByLabelText('Ciornă').parentElement],
  ])('după %s, focusul merge la elementul rămas care îl cuprindea', async (_name, from, to) => {
    show();
    const origin = from();
    origin.focus();
    press('Alocă');
    origin.blur();
    await answer(0);
    expect(to()).toHaveFocus();
    act(() => screen.getByLabelText('Denumire').focus());
    expect(to()).not.toHaveClass('focus-rest');
  });

  it('descărcarea care se termină cât e blocată ajunge la utilizator', async () => {
    vi.stubGlobal('URL', Object.assign(class extends URL {}, { createObjectURL: () => 'blob:raport', revokeObjectURL: () => undefined }));
    const clicks: boolean[] = [];
    const onClick = (event: Event) => {
      clicks.push(event.defaultPrevented);
      // jsdom nu știe să descarce: fără oprire, ar încerca o navigare.
      event.preventDefault();
    };
    window.addEventListener('click', onClick);
    show();
    press('Salvează');
    clicks.length = 0;
    saveBlob(new Blob(['raport']), 'raport.pdf');
    expect(clicks).toEqual([false]);
    window.removeEventListener('click', onClick);
    await answer(0);
  });

  it('o notificare afișată se poate închide cât e blocată', async () => {
    const host = document.body.appendChild(document.createElement('div'));
    const toast = new Toast({ content: 'Refuzat', showCloseButton: true, timeOut: 60_000 });
    toast.appendTo(host);
    toast.show();
    show();
    press('Salvează');
    expect(area()).toHaveAttribute('inert');
    const close = document.querySelector('.e-toast-close-icon');
    if (close === null) throw new Error('Notificarea nu are buton de închidere.');
    fireEvent.click(close);
    // Animația de închidere trece de secunda implicită când rulează toată suita.
    await vi.waitFor(() => expect(document.querySelector('.e-toast[role="alert"]')).toBeNull(), { timeout: 3_000 });
    toast.destroy();
    host.remove();
    await answer(0);
  });

  // Cu componentele Syncfusion adevărate: legătura dintre listă și cine a deschis-o (`aria-owns`) o pun ele.
  it('din listele antetului se poate alege și cât e blocată; din ale ecranului nu', async () => {
    const pickCompany = vi.fn();
    const pickAction = vi.fn();
    const pickItem = vi.fn();
    const items = ['Alfa', 'Beta'];
    const actions = [{ text: 'Schimbă parola' }];
    function Work() {
      const save = useExclusive();
      return (
        <>
          <button type="button" onClick={() => void save(server)()}>
            Salvează
          </button>
          <DropDownListComponent id="articol" dataSource={items} select={pickItem} />
        </>
      );
    }
    render(
      <MemoryRouter>
        <header>
          <DropDownListComponent id="firma" dataSource={items} select={pickCompany} />
          <DropDownButtonComponent id="utilizator" items={actions} select={pickAction}>
            Utilizator
          </DropDownButtonComponent>
        </header>
        <WorkArea>
          <Work />
        </WorkArea>
      </MemoryRouter>,
    );
    const open = async (id: string) => {
      const list = (document.getElementById(id) as unknown as { ej2_instances: { showPopup: () => void }[] }).ej2_instances[0];
      await act(async () => {
        list?.showPopup();
        await new Promise((resolve) => setTimeout(resolve, 50));
      });
    };
    const choose = (id: string) => {
      const item = document.querySelector(`#${id}_popup li`);
      expect(item).not.toBeNull();
      if (item !== null) fireEvent.click(item);
    };

    await open('articol');
    press('Salvează');
    choose('articol');
    expect(pickItem).not.toHaveBeenCalled();

    await open('firma');
    choose('firma');
    expect(pickCompany).toHaveBeenCalledTimes(1);
    fireEvent.click(screen.getByText('Utilizator'));
    fireEvent.click(await screen.findByText('Schimbă parola'));
    expect(pickAction).toHaveBeenCalledTimes(1);
    await answer(0);
  });

  it('focusul pe toată zona, când ecranul s-a refăcut întreg, nu are contur', async () => {
    function Page() {
      const exclusive = useExclusive();
      const [version, setVersion] = useState(1);
      const save = exclusive(async () => {
        await server();
        setVersion(2);
      });
      return (
        <div key={version}>
          <button type="button" onClick={() => void save()}>
            Salvează
          </button>
        </div>
      );
    }
    render(
      <MemoryRouter>
        <WorkArea>
          <Page />
        </WorkArea>
      </MemoryRouter>,
    );
    screen.getByText('Salvează').focus();
    press('Salvează');
    await answer(0);
    expect(area()).toHaveFocus();
    expect(area()).toHaveClass('focus-rest');
    act(() => screen.getByText('Salvează').focus());
    expect(area()).not.toHaveClass('focus-rest');
    expect(area()).toHaveAttribute('tabindex', '-1');
  });

  it('se deblochează abia când datele recitite sunt pe ecran', async () => {
    const record = { version: 1 };
    const write = () => {
      record.version = 2;
    };
    function Saved() {
      const client = useQueryClient();
      const exclusive = useExclusive();
      const row = useQuery({ queryKey: ['rand'], queryFn: () => Promise.resolve(`versiunea ${String(record.version)}`) });
      const save = exclusive(async () => {
        write();
        await client.invalidateQueries({ queryKey: ['rand'] });
      });
      return (
        <button type="button" onClick={() => void save()}>
          {row.data}
        </button>
      );
    }
    render(
      <QueryClientProvider client={new QueryClient()}>
        <MemoryRouter>
          <WorkArea>
            <Saved />
          </WorkArea>
        </MemoryRouter>
      </QueryClientProvider>,
    );
    const button = await screen.findByText('versiunea 1');
    // Textul din clipa în care dispare blocarea, nu de după ea.
    const seen: string[] = [];
    const watch = new MutationObserver(() => {
      if (!area().hasAttribute('inert')) seen.push(area().textContent);
    });
    fireEvent.click(button);
    watch.observe(area(), { attributes: true, attributeFilter: ['inert'] });
    await vi.waitFor(() => expect(seen).toHaveLength(1));
    watch.disconnect();
    expect(seen).toEqual(['versiunea 2']);
  });

  it('acțiunea ecranului părăsit nu îl blochează pe următorul', async () => {
    show();
    press('Salvează');
    press('Alt ecran');
    expect(screen.getByText('Ecranul următor')).toBeInTheDocument();
    expect(area()).not.toHaveAttribute('inert');
    await answer(0);
    expect(area()).not.toHaveAttribute('inert');
  });
});
