import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { SpvInvoices } from './DeclarationsPages';

const get = vi.fn();

vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, POST: vi.fn(), PUT: vi.fn() },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

beforeEach(() => get.mockReset());

describe('SpvInvoices (C4 3.4, 02.14 I5)', () => {
  it('loads on demand the spv invoices that explain the p300 differences', async () => {
    get.mockResolvedValue(
      ok({
        receivedCount: 2,
        sentCount: 1,
        receivedNotRegistered: [
          {
            messageId: 7,
            uploadIndex: 5007,
            partnerFiscalCode: '14399840',
            partnerName: 'Furnizor SRL',
            invoiceNumber: 'FF 46',
            issueDate: '2026-10-17',
            currencyCode: 'RON',
            taxExclusiveAmount: '500.00',
            vatAmount: '105.00',
            totalAmount: '605.00',
            isCreditNote: false,
          },
        ],
        issuedNotInSpv: [
          {
            sourceDocumentId: 9,
            documentNumber: 'FV 0009',
            documentDate: '2026-10-15',
            partnerFiscalCode: '18547290',
            partnerName: 'Client SRL',
            baseRon: '200.00',
            vatRon: '42.00',
          },
        ],
      }),
    );
    render(
      <MemoryRouter>
        <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
          <SpvInvoices returnId={12} />
        </QueryClientProvider>
      </MemoryRouter>,
    );
    expect(get).not.toHaveBeenCalled();

    await userEvent.click(screen.getByRole('button', { name: 'Arată facturile din SPV' }));
    expect(await screen.findByText(/FF 46 · 17\.10\.2026/)).toBeTruthy();
    expect(screen.getByText(/FV 0009 · 15\.10\.2026/)).toBeTruthy();
    expect(screen.getByText('În SPV, pentru perioadă: facturi primite 2; facturi emise validate 1.')).toBeTruthy();
    expect(get).toHaveBeenCalledWith('/api/finance/tax-returns/{id}/spv-invoices', { params: { path: { id: 12 } } });
  });
});
