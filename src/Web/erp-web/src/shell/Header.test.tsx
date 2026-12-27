import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { trackWrite } from '../api/pendingWrites';
import type { CurrentUser } from '../api/session';
import { browser } from '../app/browser';
import { companyStore } from '../app/company';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { Header } from './Header';

interface SelectorProps {
  readonly value: number | null;
  readonly dataSource: readonly { readonly value: number; readonly text: string }[];
  readonly select: (args: { itemData: { value: number } }) => void;
  readonly change: () => void;
}

// Selectorul Syncfusion se verifică în E2E (org.spec.ts); aici contează ce se întâmplă după alegere.
vi.mock('@syncfusion/ej2-react-dropdowns', () => ({
  DropDownListComponent: ({ value, dataSource, select, change }: SelectorProps) => (
    <div>
      <output>{dataSource.find((c) => c.value === value)?.text}</output>
      {dataSource.map((c) => (
        <button
          key={c.value}
          type="button"
          onClick={() => {
            select({ itemData: { value: c.value } });
            change();
          }}
        >
          {c.text}
        </button>
      ))}
    </div>
  ),
}));
vi.mock('@syncfusion/ej2-react-splitbuttons', () => ({ DropDownButtonComponent: () => null }));
const notify = vi.fn();
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../notifications/NotificationBell', () => ({ NotificationBell: () => null }));

const user = {
  companyId: 1,
  displayName: 'Ana Pop',
  permissions: [],
  modules: [],
  companies: [
    { id: 1, name: 'Alfa SRL' },
    { id: 2, name: 'Beta SRL' },
  ],
  nodes: [],
  companyNodes: [],
  branches: [],
  locations: [],
} as unknown as CurrentUser;

let reload: ReturnType<typeof vi.spyOn>;
let replace: ReturnType<typeof vi.spyOn>;

function renderHeader(path = '/stocuri/gestiuni') {
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MemoryRouter initialEntries={[path]}>
        <Header user={user} />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

const choose = (name: string) => userEvent.click(screen.getByRole('button', { name }));
const confirm = () => userEvent.click(screen.getByRole('button', { name: 'Schimb firma' }));
const storedCompany = () => localStorage.getItem('erp.companyId');

beforeEach(() => {
  notify.mockReset();
  companyStore.set(1);
  reload = vi.spyOn(browser, 'reload').mockImplementation(() => undefined);
  replace = vi.spyOn(browser, 'replace').mockImplementation(() => undefined);
});

afterEach(() => {
  vi.restoreAllMocks();
  unsavedChanges.clear();
  screenLock.clear();
  companyStore.set(undefined);
  localStorage.clear();
});

describe('schimbarea firmei din antet', () => {
  it('fără modificări nesalvate, reîncarcă aplicația pentru firma aleasă, fără să întrebe', async () => {
    renderHeader();
    await choose('Beta SRL');
    await waitFor(() => expect(reload).toHaveBeenCalledOnce());
    expect(screen.queryByRole('dialog')).toBeNull();
    // Pana se descarca pagina, nimic din ecran nu mai porneste o scriere.
    expect(screenLock.isLocked()).toBe(true);
    expect(storedCompany()).toBe('2');
    expect(companyStore.get()).toBe(1);
  });

  it('cu modificări nesalvate întreabă, apoi reîncarcă aplicația pentru firma aleasă', async () => {
    unsavedChanges.set('fișa', true);
    renderHeader();
    await choose('Beta SRL');
    const dialog = await screen.findByRole('dialog', { name: 'Schimbați firma curentă?' });
    expect(dialog).toHaveTextContent('Aplicația se reîncarcă pentru Beta SRL. Modificările nesalvate se pierd.');
    expect(reload).not.toHaveBeenCalled();
    expect(storedCompany()).toBe('1');

    await confirm();
    await waitFor(() => expect(reload).toHaveBeenCalledOnce());
    expect(storedCompany()).toBe('2');
    // Pagina deschisă rămâne până la capăt pe firma ei: o cerere pornită acum nu pleacă pentru cea nouă.
    expect(companyStore.get()).toBe(1);
  });

  it('„Rămân” nu schimbă nimic și păstrează modificările', async () => {
    unsavedChanges.set('fișa', true);
    renderHeader();
    await choose('Beta SRL');
    await userEvent.click(await screen.findByRole('button', { name: 'Rămân' }));
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(storedCompany()).toBe('1');
    expect(unsavedChanges.any()).toBe(true);
    expect(reload).not.toHaveBeenCalled();
  });

  it('modificările la care s-a renunțat nu mai provoacă și întrebarea browserului', async () => {
    unsavedChanges.set('fișa', true);
    renderHeader();
    await choose('Beta SRL');
    await confirm();
    await waitFor(() => expect(reload).toHaveBeenCalledOnce());
    expect(unsavedChanges.any()).toBe(false);
  });

  it('firma curentă, aleasă din nou, nu întreabă nimic', async () => {
    renderHeader();
    await choose('Alfa SRL');
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it('pe ecranul Firme se deschide fișa firmei alese', async () => {
    renderHeader('/admin/firme?nod=g-1');
    await choose('Beta SRL');
    await waitFor(() => expect(replace).toHaveBeenCalledWith('/admin/firme?nod=c-2'));
    expect(reload).not.toHaveBeenCalled();
  });

  it.each([
    { started: 'înainte de dialog', status: 200, reloads: 1, company: '2' },
    { started: 'înainte de dialog', status: 400, reloads: 0, company: '1' },
    { started: 'cu dialogul deschis', status: 200, reloads: 1, company: '2' },
    { started: 'cu dialogul deschis', status: 400, reloads: 0, company: '1' },
  ])('o salvare pornită $started se așteaptă; cu răspunsul $status, reîncărcări: $reloads', async ({ started, status, reloads, company }) => {
    let answer: (response: Response) => void = () => undefined;
    const save = () => void trackWrite(new Request('https://erp/api/x', { method: 'PUT' }), new Promise((resolve) => (answer = resolve)));
    unsavedChanges.set('fișa', true);
    renderHeader();
    if (started === 'înainte de dialog') save();
    await choose('Beta SRL');
    if (started !== 'înainte de dialog') save();
    await confirm();
    expect(screen.getByRole('button', { name: 'Schimb firma' })).toBeDisabled();
    expect(screen.getByRole('dialog')).toHaveTextContent('Se încheie operațiile în curs, apoi aplicația se reîncarcă…');
    expect(reload).not.toHaveBeenCalled();

    await act(async () => {
      answer(new Response(null, { status }));
      await new Promise((resolve) => setTimeout(resolve, 20));
    });
    expect(reload).toHaveBeenCalledTimes(reloads);
    expect(storedCompany()).toBe(company);
    // La o salvare refuzată dialogul se închide, ca eroarea de pe ecran să se vadă.
    expect(screen.queryAllByRole('dialog')).toHaveLength(reloads);
    expect(notify).toHaveBeenCalledTimes(1 - reloads);
  });

  it.each([
    { status: 200, reloads: 1, company: '2' },
    { status: 400, reloads: 0, company: '1' },
  ])('fără modificări nesalvate, o salvare pornită se așteaptă fără întrebare; cu răspunsul $status, reîncărcări: $reloads', async (expected) => {
    let answer: (response: Response) => void = () => undefined;
    void trackWrite(new Request('https://erp/api/x', { method: 'PUT' }), new Promise((resolve) => (answer = resolve)));
    renderHeader();
    await choose('Beta SRL');
    expect(await screen.findByRole('dialog')).toHaveTextContent('Se încheie operațiile în curs, apoi aplicația se reîncarcă…');
    expect(screen.getByRole('button', { name: 'Schimb firma' })).toBeDisabled();
    expect(reload).not.toHaveBeenCalled();

    await act(async () => {
      answer(new Response(null, { status: expected.status }));
      await new Promise((resolve) => setTimeout(resolve, 20));
    });
    expect(reload).toHaveBeenCalledTimes(expected.reloads);
    expect(storedCompany()).toBe(expected.company);
    expect(notify).toHaveBeenCalledTimes(1 - expected.reloads);
  });
});
