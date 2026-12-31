import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, render, screen, waitFor } from '@testing-library/react';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { ReloadError, reloadErrorDelay } from '../components/ReloadError';
import { firstName, HomePage } from './HomePage';

const get = vi.fn();

vi.mock('../api/client', () => ({ api: { GET: (path: string, init: unknown) => get(path, init) as unknown } }));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const user: CurrentUser = {
  userId: 7,
  userName: 'ion.popescu',
  displayName: 'Ion Popescu',
  language: 'ro',
  companyId: 0,
  permissions: ['Core.Partner.View', 'Core.Item.View'],
  modules: ['Core', 'Finance'],
  licenseState: 'Valid',
  companies: [],
  wholeCompany: true,
  nodes: [],
};

const period = (periodNo: number, status: number) => ({
  id: periodNo,
  periodNo,
  startDate: `2026-${String(periodNo).padStart(2, '0')}-01`,
  endDate: `2026-${String(periodNo).padStart(2, '0')}-28`,
  status,
  isImported: false,
  softClosedAt: null,
  softClosedByName: null,
  closedAt: null,
  closedByName: null,
  rowVersion: 'AA==',
});

function renderHome(current: CurrentUser) {
  const router = createMemoryRouter([
    {
      path: '/',
      Component: () => <OutletWith user={current} />,
      children: [{ index: true, element: <HomePage now={new Date('2026-11-15T22:30:00Z')} /> }],
    },
  ]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
}

function OutletWith({ user: current }: { readonly user: CurrentUser }) {
  return (
    <>
      <ReloadError />
      <Outlet context={current} />
    </>
  );
}

describe('pagina Acasă', () => {
  beforeEach(() => {
    get.mockReset();
  });

  it('salută după prenume, cu data din fusul orar al României', () => {
    renderHome(user);

    expect(screen.getByRole('heading', { level: 1, name: 'Bună ziua, Ion' })).toBeInTheDocument();
    // 22:30 UTC = 00:30 pe 16 noiembrie la Bucuresti
    expect(screen.getByText('Luni, 16 noiembrie 2026')).toBeInTheDocument();
    expect(screen.getByText('Finanțe și contabilitate')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    // Fara drepturi pe ecranele tinta, fara actiuni rapide; fara firma, fara perioada.
    expect(screen.queryByRole('heading', { name: 'Acțiuni rapide' })).not.toBeInTheDocument();
    expect(get).not.toHaveBeenCalled();
  });

  it('folosește numele de utilizator când numele afișat lipsește', () => {
    expect(firstName('  ', 'ion.popescu')).toBe('ion.popescu');
    expect(firstName('Ion Popescu', 'ion.popescu')).toBe('Ion');
  });

  it('avertizează când licența e doar pentru consultare', () => {
    renderHome({ ...user, licenseState: 'ReadOnly' });

    expect(screen.getByRole('alert')).toHaveTextContent('doar pentru consultare');
  });

  it('anunță fără urgență licența care expiră în curând', () => {
    renderHome({ ...user, licenseState: 'ExpiringSoon' });

    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('expiră în curând');
  });

  it('arată starea goală când licența nu are module', () => {
    renderHome({ ...user, modules: [] });

    expect(screen.getByText('Licența nu are module active.')).toBeInTheDocument();
  });

  it('arată acțiunile rapide permise și prima lună deschisă a firmei', async () => {
    get.mockResolvedValue(ok([{ id: 1, year: 2026, periods: [period(9, 3), period(11, 1), period(10, 1)] }]));

    renderHome({
      ...user,
      companyId: 3,
      modules: ['Core', 'Finance', 'Purchasing'],
      permissions: ['Fin.Period.View', 'Fin.ManualEntry.Create', 'Purch.Inbox.View', 'Purch.Order.View'],
    });

    expect(await screen.findByText('Luni, 16 noiembrie 2026 · Perioada deschisă: octombrie 2026')).toBeInTheDocument();
    expect(get).toHaveBeenCalledWith('/api/finance/periods', expect.anything());
    expect(screen.getByRole('link', { name: 'Notă contabilă' })).toHaveAttribute('href', '/finante/contabilitate/note/noua');
    expect(screen.getByRole('link', { name: 'Preia facturi SPV' })).toHaveAttribute('href', '/achizitii/facturi/inbox');
    expect(screen.queryByRole('link', { name: 'Comandă de achiziție' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Extras bancar' })).not.toBeInTheDocument();
  });

  it('fără luna deschisă (citire eșuată) subtitlul rămâne cu data, iar cadrul nu anunță nimic (R241)', async () => {
    get.mockRejectedValue(new Error('Fără rețea'));
    renderHome({ ...user, companyId: 3, modules: ['Finance'], permissions: ['Fin.Period.View'] });
    await waitFor(() => expect(get).toHaveBeenCalled());
    await act(() => new Promise((resolve) => setTimeout(resolve, reloadErrorDelay + 100)));
    expect(screen.getByText('Luni, 16 noiembrie 2026')).toBeInTheDocument();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('ascunde acțiunile modulelor fără licență', () => {
    renderHome({ ...user, companyId: 3, modules: ['Core'], permissions: ['Fin.ManualEntry.Create', 'Fin.Period.View'] });

    expect(screen.queryByRole('heading', { name: 'Acțiuni rapide' })).not.toBeInTheDocument();
    expect(get).not.toHaveBeenCalled();
  });
});
