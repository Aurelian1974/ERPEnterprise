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
    expenseTypes: [
      { id: 1, code: 'MATERIALE', name: 'Materiale', isPerDiem: false, dailyAmount: null, nonTaxableDailyLimit: null },
      { id: 8, code: 'DIURNA-INT', name: 'Diurnă internă', isPerDiem: true, dailyAmount: '50.00', nonTaxableDailyLimit: '57.50' },
    ],
    dimensions: [
      { id: 21, dimensionType: 'COST_CENTER', code: 'SED', name: 'Sediu' },
      { id: 31, dimensionType: 'PROJECT', code: 'EXT', name: 'Extindere' },
    ],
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
  costCenterName: null,
  projectName: null,
});
/** Bon cu toate detaliile puse (de exemplu prin API); proiectul lui e între timp inactiv, deci lipsește din liste. */
const receiptLine: ExpenseReportDetail['lines'][number] = {
  ...invoiceLine(false),
  justificationKind: Justification.Receipt,
  documentNo: 'BF 7',
  documentDate: '2026-11-12',
  supplierFiscalCode: 'RO123',
  supplierInvoiceId: null,
  vatAmount: '34.71',
  costCenterId: 21,
  projectId: 32,
  projectName: 'VEC · Proiect vechi',
  note: 'Cazare Cluj',
};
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
    // Furnizorul, data și centrul de cost sunt ale facturii; pe linie rămâne numai nota.
    expect(screen.queryByRole('textbox', { name: 'Cod fiscal furnizor' })).not.toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Notă' })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Salvează ciorna' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({
      body: {
        lines: [
          {
            supplierInvoiceId: 88,
            documentNo: 'FF 88',
            documentDate: '2026-11-12',
            amount: '350.50',
            vatAmount: null,
            justificationKind: Justification.CompanyInvoice,
          },
        ],
      },
    });
  });

  it('zilele de diurnă scrise în două feluri posibile opresc salvarea în câmpul lor', async () => {
    const perDiem = { ...receiptLine, expenseTypeId: 8, isPerDiem: true, justificationKind: Justification.Other, vatAmount: '0.00', days: '2.00' };
    renderPage(['Fin.ExpenseReport.Create'], ReportStatus.Draft, '?id=5', [perDiem]);
    const days = await screen.findByRole('textbox', { name: 'Zile de diurnă' });
    expect(days).toHaveValue('2.00');
    await userEvent.clear(days);
    await userEvent.type(days, '1.500');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează ciorna' }));
    await waitFor(() => expect(days).toHaveFocus());
    expect(put).not.toHaveBeenCalled();
    await userEvent.clear(days);
    await userEvent.type(days, '1,5');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează ciorna' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({ body: { lines: [{ days: '1.5', amount: null }] } });
  });

  it('salvarea păstrează detaliile liniei și trimite ce s-a schimbat', async () => {
    renderPage(['Fin.ExpenseReport.Create'], ReportStatus.Draft, '?id=5', [receiptLine]);
    const note = await screen.findByRole('textbox', { name: 'Notă' });
    expect(note).toHaveValue('Cazare Cluj');
    expect(screen.getByRole('textbox', { name: 'Cod fiscal furnizor' })).toHaveValue('RO123');
    expect(screen.getByDisplayValue('12.11.2026')).toBeInTheDocument();
    // Lista Syncfusion ține textul ales în mai multe elemente.
    expect(screen.getAllByDisplayValue('SED · Sediu')).not.toHaveLength(0);
    expect(screen.getAllByDisplayValue('VEC · Proiect vechi')).not.toHaveLength(0);
    expect(screen.queryByText(/Linia cu TVA intră în jurnalul de cumpărări/)).not.toBeInTheDocument();
    await userEvent.type(note, ' 2 nopți');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează ciorna' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({
      body: { lines: [{ documentDate: '2026-11-12', supplierFiscalCode: 'RO123', costCenterId: 21, projectId: 32, note: 'Cazare Cluj 2 nopți' }] },
    });
  });

  it('factura salvată pleacă fără cod fiscal, cu dimensiunile ascunse neschimbate', async () => {
    renderPage(['Fin.ExpenseReport.Create'], ReportStatus.Draft, '?id=5', [
      { ...invoiceLine(true), supplierFiscalCode: 'RO123', costCenterId: 21, projectId: 32 },
    ]);
    await userEvent.type(await screen.findByRole('textbox', { name: 'Notă' }), 'Plătită cu cardul');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează ciorna' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({
      body: { lines: [{ supplierInvoiceId: 77, supplierFiscalCode: null, costCenterId: 21, projectId: 32, note: 'Plătită cu cardul' }] },
    });
  });

  it('codul fiscal prea lung rămas pe o diurnă se vede, cu eroarea lui', async () => {
    renderPage(['Fin.ExpenseReport.Create'], ReportStatus.Draft, '?id=5', [
      { ...receiptLine, expenseTypeId: 8, isPerDiem: true, justificationKind: Justification.PerDiem, days: '3', supplierFiscalCode: 'RO1234567890123456789' },
    ]);
    const note = await screen.findByRole('textbox', { name: 'Notă' });
    expect(screen.queryByRole('textbox', { name: 'Cod fiscal furnizor' })).not.toBeInTheDocument();
    await userEvent.type(note, '.');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează ciorna' }));
    expect(await screen.findByText('Cel mult 20 de caractere.')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Cod fiscal furnizor' })).toHaveAttribute('aria-invalid', 'true');
    expect(put).not.toHaveBeenCalled();
  });

  it('linia cu TVA fără codul fiscal al furnizorului e semnalată', async () => {
    renderPage(['Fin.ExpenseReport.Create'], ReportStatus.Draft, '?id=5', [{ ...receiptLine, supplierFiscalCode: null }]);
    expect(await screen.findByText(/Linia cu TVA intră în jurnalul de cumpărări/)).toBeInTheDocument();
    await userEvent.type(screen.getByRole('textbox', { name: 'Cod fiscal furnizor' }), 'ro77');
    await waitFor(() => expect(screen.queryByText(/Linia cu TVA intră în jurnalul de cumpărări/)).not.toBeInTheDocument());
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
