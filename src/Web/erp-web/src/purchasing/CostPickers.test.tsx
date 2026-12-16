import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LandedCostPage, ReceiptCostsPanel } from './ImportPages';

const get = vi.fn();
const post = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, POST: (path: string, init: unknown) => post(path, init) as unknown },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const invoiceRow = { id: 41, number: 'FF 0041', supplierDocNo: 'TR-9', partnerName: 'TRANS CARGO', documentDate: '2026-12-02', status: 3 };
const line = (id: number, lineNumber: number, lineKind: number, variantName: string) => ({ id, lineNumber, lineKind, variantName, netAmountRon: '1200.00' });
const receipt = (id: number, number: string, partnerName: string, status: number) => ({
  id,
  number,
  partnerName,
  status,
  receiptDate: '2026-12-01',
  supplierDocNo: `AV ${id}`,
  netAmountRon: '5000.00',
});

const data: Record<string, unknown> = {
  '/api/core/me': { companyId: 1, permissions: ['Purch.Receipt.Edit'], modules: ['Purchasing'] },
  '/api/purchasing/invoices': [invoiceRow],
  '/api/purchasing/invoices/{id}': {
    lines: [line(501, 1, 1, 'Marfă paletizată'), line(502, 2, 3, 'Transport extern'), line(503, 3, 3, 'Manipulare'), line(504, 4, 2, 'Consultanță')],
  },
  '/api/purchasing/receipts': [receipt(7, 'NIR 0007', 'COS 2000', 3), receipt(8, 'NIR 0008', 'DELTA IMPEX', 3)],
  '/api/purchasing/customs-declarations': [
    { id: 3, number: 'DVI 0003', mrn: '26ROBU1', partnerName: 'COS 2000', declarationDate: '2026-12-01', status: 3 },
    { id: 4, number: null, mrn: '26ROBU2', partnerName: 'COS 2000', declarationDate: '2026-12-03', status: 1 },
  ],
  '/api/purchasing/receipts/{id}/costs': [],
};

function renderAt(element: React.ReactElement) {
  const router = createMemoryRouter([{ path: '/', element }]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
}

describe('costurile de import: alegerea din liste', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    get.mockImplementation((path: string) => Promise.resolve(ok(data[path] ?? [])));
    post.mockResolvedValue(ok({ basis: 1, amountRon: '1200.00', lines: [] }));
  });

  it('a6-03: repartizează liniile de cost bifate ale facturii alese pe NIR-urile validate bifate', async () => {
    renderAt(<LandedCostPage />);
    const allocate = screen.getByRole('button', { name: 'Repartizează' });
    expect(allocate).toBeDisabled();

    await userEvent.selectOptions(
      await screen.findByLabelText('Factura de cost'),
      await screen.findByRole('option', { name: /FF 0041 · TRANS CARGO · 02\.12\.2026/ }),
    );
    // Numai liniile de cost de achiziție (felul 3): marfa și serviciile nu se repartizează.
    const lines = within(await screen.findByRole('table', { name: 'Liniile de cost' }));
    expect(lines.queryByText(/Marfă paletizată/)).toBeNull();
    expect(lines.queryByText(/Consultanță/)).toBeNull();
    await userEvent.click(lines.getByLabelText(/2\. Transport extern/));
    expect(allocate).toBeDisabled();

    // NIR-urile validate se cer serverului după stare; căutarea restrânge lista după furnizor.
    expect(get).toHaveBeenCalledWith('/api/purchasing/receipts', expect.objectContaining({ params: { query: { Status: 3 } } }));
    const receipts = within(screen.getByRole('table', { name: 'NIR-urile' }));
    await userEvent.type(screen.getByRole('searchbox', { name: 'NIR-urile' }), 'delta');
    expect(receipts.queryByLabelText('NIR 0007')).toBeNull();
    await userEvent.click(receipts.getByLabelText('NIR 0008'));
    expect(allocate).toBeEnabled();

    await userEvent.click(allocate);
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    expect(post).toHaveBeenCalledWith('/api/purchasing/landed-costs', {
      body: { invoiceId: 41, invoiceLineIds: [502], receiptIds: [8], component: 4, basis: null, manualAmounts: null, allocationDate: null },
    });
  });

  it('a6-02: aplică pe NIR DVI-ul validat ales și liniile de cost cu componenta lor', async () => {
    renderAt(<ReceiptCostsPanel receiptId={7} draft />);
    const apply = await screen.findByRole('button', { name: 'Aplică costurile de import' });
    expect(apply).toBeDisabled();

    // Numai DVI-urile validate.
    await screen.findByRole('option', { name: /DVI 0003/ });
    expect(screen.queryByRole('option', { name: /26ROBU2/ })).toBeNull();
    await userEvent.selectOptions(screen.getByLabelText('DVI'), '3');
    await userEvent.selectOptions(screen.getByLabelText('Factura de cost'), await screen.findByRole('option', { name: /FF 0041/ }));
    await userEvent.click(await screen.findByLabelText(/2\. Transport extern/));
    await userEvent.selectOptions(screen.getByLabelText('Componenta liniei 2'), 'Transport extern');
    await userEvent.click(screen.getByLabelText(/3\. Manipulare/));
    expect(screen.getByText('Linii de cost alese: 2')).toBeInTheDocument();

    await userEvent.click(apply);
    await waitFor(() => expect(post).toHaveBeenCalledTimes(1));
    expect(post).toHaveBeenCalledWith('/api/purchasing/receipts/{id}/import-costs', {
      params: { path: { id: 7 } },
      body: {
        receiptId: 7,
        declarationId: 3,
        costLines: [
          { invoiceLineId: 502, component: 4, basis: null },
          { invoiceLineId: 503, component: 9, basis: null },
        ],
      },
    });
  });
});
