import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { NotifierProvider } from '../components/Notifier';
import { ReportStatus, type ExpenseReportDetail, type ExpenseReportPage } from './advanceApi';
import { ExpenseReportsPage } from './ExpenseReportsPage';

// Toast-ul Syncfusion manipuleaza DOM-ul direct (animatii); in jsdom nu se monteaza.
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

const get = vi.fn();
const post = vi.fn();

vi.mock('../api/client', () => ({
  api: {
    GET: (path: string, init: unknown) => get(path, init) as unknown,
    POST: (path: string, init: unknown) => post(path, init) as unknown,
    PUT: vi.fn(),
  },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });
const page: ExpenseReportPage = {
  reports: [
    {
      id: 5,
      number: null,
      documentDate: '2026-11-13',
      employeeName: 'Dana Test',
      cashAdvanceId: null,
      totalJustified: '200.00',
      difference: '200.00',
      status: ReportStatus.Submitted,
    },
  ],
  openAdvances: [],
  lookups: { employees: [], cashAccounts: [], expenseTypes: [] },
};
const report = (status: number): ExpenseReportDetail => ({
  id: 5,
  employeeId: 3,
  employeeName: 'Dana Test',
  cashAdvanceId: null,
  advanceGranted: null,
  number: null,
  documentDate: '2026-11-13',
  currencyCode: 'RON',
  totalJustified: '200.00',
  advanceAmount: '0.00',
  difference: '200.00',
  description: null,
  status: status,
  createdBy: 9,
  createdByName: 'Ana Ionescu',
  createdAt: '2026-11-13T08:00:00Z',
  submittedAt: '2026-11-13T09:00:00Z',
  submittedByName: 'Ana Ionescu',
  approvedAt: null,
  approvedByName: null,
  validatedAt: null,
  settlementCashDocumentId: null,
  settlementNumber: null,
  settlementStatus: null,
  lines: [],
  rowVersion: 'AAAA',
  returnedAt: null,
  returnedByName: null,
  returnReason: null,
});

function renderPage(permissions: string[], status: number, search: string) {
  const user = { permissions } as unknown as CurrentUser;
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: <ExpenseReportsPage /> }] }], {
    initialEntries: [`/${search}`],
  });
  get.mockImplementation((path: string) =>
    Promise.resolve(path === '/api/finance/expense-reports' ? ok(page) : path.endsWith('/receipts') ? ok([]) : ok(report(status))),
  );
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <NotifierProvider>
        <RouterProvider router={router} />
      </NotifierProvider>
    </QueryClientProvider>,
  );
}

describe('Deconturi de cheltuieli pentru cine nu le întocmește (F1 8)', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    post.mockResolvedValue(ok({ id: 5, rowVersion: 'BBBB' }));
  });

  it('aprobatorul aprobă sau respinge, dar nu întocmește și nu atașează bonuri', async () => {
    renderPage(['Fin.ExpenseReport.Approve'], ReportStatus.Submitted, '?id=5');
    const approve = await screen.findByRole('button', { name: 'Aprobă' });
    expect(screen.getByRole('button', { name: 'Respinge' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: '+ Decont nou' })).not.toBeInTheDocument();
    expect(screen.queryByText('Atașează bon (PDF sau imagine)')).not.toBeInTheDocument();
    await userEvent.click(approve);
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    expect(post.mock.calls[0]?.[0]).toBe('/api/finance/expense-reports/{id}/approve');
  });

  it('adresa decontului nou nu deschide formularul fără dreptul de întocmire', async () => {
    renderPage(['Fin.ExpenseReport.Approve'], ReportStatus.Submitted, '?nou=1');
    expect(await screen.findByText('Dana Test · 13.11.2026')).toBeInTheDocument();
    expect(screen.queryByRole('form')).not.toBeInTheDocument();
  });

  it('casa diferenței o alege numai cine validează', async () => {
    renderPage(['Fin.ExpenseReport.Approve'], ReportStatus.Approved, '?id=5');
    expect(await screen.findByRole('button', { name: 'Respinge' })).toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Casa în care se închide diferența' })).not.toBeInTheDocument();
  });

  it('cine întocmește și validează le are pe toate', async () => {
    renderPage(['Fin.ExpenseReport.Create', 'Fin.ExpenseReport.Validate'], ReportStatus.Approved, '?id=5');
    expect(await screen.findByRole('combobox', { name: 'Casa în care se închide diferența' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '+ Decont nou' })).toBeInTheDocument();
    expect(screen.getByText('Atașează bon (PDF sau imagine)')).toBeInTheDocument();
  });
});
