import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { NotifierProvider } from '../components/Notifier';
import { Justification, ReportStatus, type ExpenseReportDetail, type ExpenseReportPage } from './advanceApi';
import { ExpenseReportsPage } from './ExpenseReportsPage';

// Toast-ul Syncfusion manipuleaza DOM-ul direct (animatii); in jsdom nu se monteaza.
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

// Lista cu cautare a Syncfusion e inlocuita cu un buton care ia primul rezultat al cautarii.
vi.mock('../inventory/LotPickers', () => ({
  SearchPicker: ({ find, onPick }: { find: (text: string) => Promise<{ value: string; text: string }[]>; onPick: (item: unknown) => void }) => (
    <button type="button" onClick={() => void find('').then((items) => onPick(items[0]))}>
      alege factura
    </button>
  ),
}));

const get = vi.fn();
const post = vi.fn();
const put = vi.fn();
let invoiceCurrency = 'RON';

vi.mock('../api/client', () => ({
  api: {
    GET: (path: string, init: unknown) => get(path, init) as unknown,
    POST: (path: string, init: unknown) => post(path, init) as unknown,
    PUT: (path: string, init: unknown) => put(path, init) as unknown,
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
  lookups: {
    employees: [],
    cashAccounts: [],
    expenseTypes: [{ id: 1, code: 'MATERIALE', name: 'Materiale', isPerDiem: false, dailyAmount: null, nonTaxableDailyLimit: null }],
  },
};
const invoiceLine = (posted: boolean): ExpenseReportDetail['lines'][number] => ({
  id: 1,
  lineNumber: 1,
  expenseTypeId: 1,
  expenseTypeCode: 'MATERIALE',
  expenseTypeName: 'Materiale',
  isPerDiem: false,
  justificationKind: Justification.CompanyInvoice,
  documentNo: 'FF 77',
  documentDate: null,
  supplierFiscalCode: null,
  supplierInvoiceId: 77,
  amount: '200.00',
  vatAmount: '0.00',
  costCenterId: null,
  projectId: null,
  days: null,
  dailyAmount: null,
  nonTaxableAmount: null,
  taxableAmount: null,
  note: null,
  vatDeductionPercent: '100.00',
  supplierInvoiceNo: posted ? 'FF 77' : null,
  supplierName: posted ? 'Agro Nord' : null,
});
const report = (status: number, lines: ExpenseReportDetail['lines'] = []): ExpenseReportDetail => ({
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
  lines,
  rowVersion: 'AAAA',
  returnedAt: null,
  returnedByName: null,
  returnReason: null,
});

function renderPage(permissions: string[], status: number, search: string, lines: ExpenseReportDetail['lines'] = []) {
  const user = { permissions, modules: ['Finance', 'Purchasing'] } as unknown as CurrentUser;
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: <ExpenseReportsPage /> }] }], {
    initialEntries: [`/${search}`],
  });
  get.mockImplementation((path: string) =>
    Promise.resolve(
      path === '/api/finance/expense-reports'
        ? ok(page)
        : path.endsWith('/receipts')
          ? ok([])
          : path.endsWith('/supplier-invoices')
            ? ok([
                { id: 88, documentNo: 'FF 88', documentDate: '2026-11-12', supplierName: 'Exhaust SRL', currencyCode: invoiceCurrency, openAmount: '350.50' },
              ])
            : ok(report(status, lines)),
    ),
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
    put.mockReset();
    invoiceCurrency = 'RON';
    put.mockResolvedValue(ok({ id: 5, rowVersion: 'BBBB' }));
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

  it('factura aleasă completează numărul și suma, iar salvarea o trimite fără TVA', async () => {
    renderPage(['Fin.ExpenseReport.Create'], ReportStatus.Draft, '?id=5', [invoiceLine(true)]);
    await userEvent.click(await screen.findByRole('button', { name: 'alege factura' }));
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Sumă / zile' })).toHaveValue('350,50'));
    await userEvent.click(screen.getByRole('button', { name: 'Salvează ciorna' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({
      body: { lines: [{ supplierInvoiceId: 88, documentNo: 'FF 88', amount: '350.50', vatAmount: null, justificationKind: Justification.CompanyInvoice }] },
    });
  });

  it('factura în valută nu propune suma și nu păstrează suma facturii dinainte', async () => {
    invoiceCurrency = 'EUR';
    renderPage(['Fin.ExpenseReport.Create'], ReportStatus.Draft, '?id=5', [invoiceLine(true)]);
    expect(await screen.findByRole('textbox', { name: 'Sumă / zile' })).toHaveValue('200,00');
    await userEvent.click(screen.getByRole('button', { name: 'alege factura' }));
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Sumă / zile' })).toHaveValue(''));
  });

  it('factura nevalidată în Achiziții e semnalată pe linie, și celui care validează', async () => {
    renderPage(['Fin.ExpenseReport.Validate'], ReportStatus.Approved, '?id=5', [invoiceLine(false)]);
    expect(await screen.findByText(/Factura nu este validată în Achiziții/)).toBeInTheDocument();
    expect(screen.getByText('FF 77')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'alege factura' })).not.toBeInTheDocument();
  });

  it('factura validată își arată numărul și furnizorul, fără avertisment', async () => {
    renderPage(['Fin.ExpenseReport.Validate'], ReportStatus.Approved, '?id=5', [invoiceLine(true)]);
    expect(await screen.findByText('FF 77 · Agro Nord')).toBeInTheDocument();
    expect(screen.queryByText(/Factura nu este validată în Achiziții/)).not.toBeInTheDocument();
  });
});
