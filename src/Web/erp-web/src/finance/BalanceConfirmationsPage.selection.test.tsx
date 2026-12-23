import { act, fireEvent, render, screen, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { BalanceConfirmationsPage } from './BalanceConfirmationsPage';

vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));
vi.mock('../components/DateInput', () => ({ DateInput: () => null }));

/** Starea confirmării: 1 trimisă (fără răspuns încă), 2 confirmată. */
const confirmation = (id: number, partnerName: string, status: number) => ({
  id,
  batchId: 1,
  partnerId: id,
  partnerName,
  role: 1,
  number: `CS ${String(id)}`,
  asOfDate: '2026-11-30',
  ourBalance: '100.00',
  partnerBalance: null,
  difference: null,
  status,
  responseDate: null,
  responseNote: null,
  isResolved: false,
  rowVersion: 'AA',
});
const batch = { id: 1, number: 'L1', asOfDate: '2026-11-30', minBalance: '0.00', total: 2, confirmed: 0, contested: 0, unanswered: 2 };
let items = [confirmation(1, 'Alfa SRL', 1), confirmation(2, 'Beta SRL', 1)];
const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });
vi.mock('../api/client', () => ({
  api: {
    GET: () => Promise.resolve(ok({ batches: [batch, { ...batch, id: 2, number: 'L2' }], items })),
    POST: () => {
      // Răspunsul salvat confirmă soldul: confirmarea iese din lista „Fără răspuns”.
      items = [confirmation(1, 'Alfa SRL', 2), confirmation(2, 'Beta SRL', 1)];
      return Promise.resolve(ok({}));
    },
  },
}));

function show() {
  const user = { permissions: ['Fin.BalanceConfirmation.Manage'] };
  const router = createMemoryRouter([
    { path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: <BalanceConfirmationsPage /> }] },
  ]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <RouterProvider router={router} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}
const unanswered = () => within(screen.getByRole('group', { name: 'Filtru confirmări' })).getByRole('button', { name: 'Fără răspuns' });
const heading = () => screen.getByRole('heading', { level: 2 }).textContent;
const note = () => {
  const [box] = screen.getAllByRole('textbox');
  if (box === undefined) throw new Error('Fișa confirmării nu are câmpuri.');
  return box;
};

describe('Confirmări de sold: selecția păzită (UI-12, UI-18, R202)', () => {
  afterEach(() => {
    unsavedChanges.clear();
    items = [confirmation(1, 'Alfa SRL', 1), confirmation(2, 'Beta SRL', 1)];
  });

  it('salvarea răspunsului care scoate confirmarea din filtrul „Fără răspuns” lasă fișa ei deschisă; alt filtru o readuce pe primul rând', async () => {
    show();
    await screen.findByRole('heading', { level: 2, name: /Alfa SRL/ });
    fireEvent.click(unanswered());
    expect(heading()).toContain('Alfa SRL');
    fireEvent.change(note(), { target: { value: 'confirmat telefonic' } });
    expect(unsavedChanges.any()).toBe(true);
    const seen: (string | null)[] = [];
    const watch = new MutationObserver(() => seen.push(heading()));
    watch.observe(document.body, { childList: true, subtree: true, characterData: true });
    fireEvent.click(screen.getByRole('button', { name: 'Salvează răspunsul' }));
    await screen.findByRole('heading', { level: 2, name: /Alfa SRL.*Confirmată/ });
    watch.disconnect();
    // Rândul a ieșit din lista filtrată, dar fișa lui a rămas; nicio clipă nu s-a văzut fișa celeilalte confirmări.
    expect(screen.queryByText('Alfa SRL', { selector: 'div.strong' })).toBeNull();
    expect(seen.some((text) => text?.includes('Beta SRL') === true)).toBe(false);
    expect(unsavedChanges.any()).toBe(false);

    // Fără modificări nesalvate, alt filtru readuce fișa pe primul rând al listei lui.
    await act(async () => {
      fireEvent.click(unanswered());
      await Promise.resolve();
    });
    expect(heading()).toContain('Beta SRL');
  });

  it('alt lot întreabă cât răspunsul are modificări; „Rămân” păstrează lotul și nota', async () => {
    show();
    await screen.findByRole('heading', { level: 2, name: /Alfa SRL/ });
    fireEvent.change(note(), { target: { value: 'confirmat telefonic' } });
    const lot = screen.getByRole<HTMLSelectElement>('combobox', { name: /Lotul/ });
    fireEvent.change(lot, { target: { value: '2' } });
    expect(unsavedChanges.isAsking()).toBe(true);
    await act(async () => {
      unsavedChanges.answer(false);
      await Promise.resolve();
    });
    expect(lot.value).toBe('1');
    expect(note()).toHaveValue('confirmat telefonic');
  });
});
