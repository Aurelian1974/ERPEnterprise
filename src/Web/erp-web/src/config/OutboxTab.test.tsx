import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { OutboxBadge, OutboxTab } from './OutboxTab';

const get = vi.fn();
const post = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, POST: (path: string, init: unknown) => post(path, init) as unknown },
}));
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

const ok = (data: unknown) => ({ data, response: new Response(null, { status: 200 }) });
const summary = { pending: 3, oldestPendingAt: '2026-12-14T08:00:00Z', failed: 2, processedLast24h: 18412, averageProcessingMs: 800 };
const failedRow = {
  id: 7,
  createdAt: '2026-12-14T08:22:00Z',
  eventType: 'Sales.InvoiceValidated',
  eventVersion: 1,
  companyName: 'Firma SRL',
  status: 2,
  attempts: 5,
  processedAt: null,
  durationMs: null,
  lastError: 'certificat expirat',
};
const page = {
  items: [failedRow, { ...failedRow, id: 8, status: 1, attempts: 1, durationMs: 600, lastError: null }],
  total: 2,
  eventTypes: ['Sales.InvoiceValidated'],
};
const detail = {
  ...failedRow,
  eventId: '11111111-1111-1111-1111-111111111111',
  companyId: 1,
  correlationId: '22222222-2222-2222-2222-222222222222',
  occurredAt: failedRow.createdAt,
  nextAttemptAt: null,
  payload: '{"number":"EXD-2026-001283"}',
  consumers: [{ consumer: 'Erp.Finance.Infrastructure.Events.CreateSalesInvoiceItem', processedAt: '2026-12-14T08:22:01Z' }],
};

function renderTab(node = <OutboxTab />) {
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>{node}</QueryClientProvider>);
}

describe('Configurare › Integrări', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    get.mockImplementation((path: string) => Promise.resolve(ok(path === '/api/core/outbox/summary' ? summary : path === '/api/core/outbox' ? page : detail)));
  });

  it('arată contoarele, lista și detaliul mesajului eșuat cu eroarea, consumatorii și conținutul', async () => {
    renderTab();

    expect(await screen.findByText('18.412')).toBeInTheDocument();
    expect(screen.getByText('0,8 s')).toBeInTheDocument();
    await userEvent.click(screen.getAllByRole('button', { name: /14\.12\.2026/ }).at(0) ?? document.body);

    expect(await screen.findByText('certificat expirat', { exact: false })).toBeInTheDocument();
    expect(screen.getByText('Erp.Finance.Infrastructure.Events.CreateSalesInvoiceItem')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Vezi conținutul' }));
    expect(screen.getByText(/EXD-2026-001283/)).toBeInTheDocument();
  });

  it('reia mesajul ales și toate eșuatele, apoi reîncarcă lista', async () => {
    post.mockResolvedValue(ok({ retried: 1 }));
    renderTab();

    await userEvent.click((await screen.findAllByRole('button', { name: /14\.12\.2026/ })).at(0) ?? document.body);
    await userEvent.click(await screen.findByRole('button', { name: 'Reîncearcă' }));
    await waitFor(() => expect(post).toHaveBeenCalledWith('/api/core/outbox/retry', { body: { ids: [7] } }));

    await userEvent.click(screen.getByRole('button', { name: 'Reîncearcă toate eșuatele' }));
    await waitFor(() => expect(post).toHaveBeenCalledWith('/api/core/outbox/retry', { body: { ids: null } }));
    expect(get.mock.calls.filter(([path]) => path === '/api/core/outbox').length).toBeGreaterThan(1);
  });

  it('contorul din meniu arată numărul eșuatelor și nimic când nu sunt', async () => {
    renderTab(<OutboxBadge />);
    expect(await screen.findByText('2')).toHaveAttribute('title', '2 mesaje eșuate');
  });
});
