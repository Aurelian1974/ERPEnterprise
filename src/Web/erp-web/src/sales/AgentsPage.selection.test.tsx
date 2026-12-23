import { act, fireEvent, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { AgentsPage } from './AgentsPage';

vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));
vi.mock('../components/DateInput', () => ({ DateInput: () => null }));
vi.mock('../inventory/LotPickers', () => ({ PartnerPicker: () => null }));

const agent = { id: 1, code: 'A1', name: 'Ana Pop', agentKind: 1, isActive: true, openPortfolioRows: 2, rowVersion: 'AA' };
const row = (id: number, zone: string) => ({
  id,
  agentId: 1,
  salesZoneId: id,
  salesZoneName: zone,
  isPrimary: true,
  validFrom: '2026-01-01',
  validTo: null,
  rowVersion: 'AA',
});
const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });
vi.mock('../api/client', () => ({
  api: {
    GET: (path: string) =>
      Promise.resolve(
        ok(
          path === '/api/core/me'
            ? { companyId: 1, permissions: ['Sales.Agent.Manage'] }
            : path === '/api/sales/agents'
              ? [agent]
              : path === '/api/sales/portfolio'
                ? [row(1, 'Zona Nord'), row(2, 'Zona Sud')]
                : [],
        ),
      ),
  },
}));

function show() {
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet />, children: [{ index: true, element: <AgentsPage /> }] }]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <RouterProvider router={router} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}
const answer = (discard: boolean) =>
  act(async () => {
    unsavedChanges.answer(discard);
    await Promise.resolve();
  });
const role = () => screen.getByDisplayValue('Principal');

describe('Agenți: portofoliul lângă fișa agentului (UI-18, R202)', () => {
  afterEach(() => unsavedChanges.clear());

  it('alt rând de portofoliu întreabă numai pentru formularul de portofoliu; fișa agentului rămâne păzită', async () => {
    show();
    fireEvent.change(await screen.findByDisplayValue('Ana Pop'), { target: { value: 'Ana Popa' } });
    expect(unsavedChanges.any()).toBe(true);

    // Fișa agentului are modificări, dar deschiderea unui rând de portofoliu nu o înlocuiește: fără întrebare.
    fireEvent.click(await screen.findByText('Zona Nord'));
    expect(unsavedChanges.isAsking()).toBe(false);
    expect(role()).toBeInTheDocument();

    // Formularul de portofoliu modificat: alt rând întreabă; „Rămân” îl păstrează.
    fireEvent.change(role(), { target: { value: '0' } });
    fireEvent.click(screen.getByText('Zona Sud'));
    expect(unsavedChanges.isAsking()).toBe(true);
    await answer(false);
    expect(screen.getByDisplayValue('Secundar')).toBeInTheDocument();

    // „Renunț” deschide celălalt rând; modificarea din fișa agentului e tot pe ecran și tot păzită.
    fireEvent.click(screen.getByText('Zona Sud'));
    await answer(true);
    expect(role()).toBeInTheDocument();
    expect(screen.getByDisplayValue('Ana Popa')).toBeInTheDocument();
    expect(unsavedChanges.any()).toBe(true);

    // Schimbarea tabului ar înlocui fișa agentului: întreabă.
    fireEvent.click(screen.getByRole('tab', { name: 'Zone' }));
    expect(unsavedChanges.isAsking()).toBe(true);
    await answer(false);
    expect(screen.getByDisplayValue('Ana Popa')).toBeInTheDocument();
  });
});
