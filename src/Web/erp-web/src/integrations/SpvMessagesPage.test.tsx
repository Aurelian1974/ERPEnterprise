import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NotifierProvider } from '../components/Notifier';
import { SpvMessagesPage } from './SpvMessagesPage';

const get = vi.fn();
const post = vi.fn();
let permissions = ['Intg.Message.View', 'Intg.Message.Retry'];

vi.mock('../api/client', () => ({
  api: {
    GET: (path: string, init: unknown) => get(path, init) as unknown,
    POST: (path: string, init: unknown) => post(path, init) as unknown,
  },
}));

vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

vi.mock('../components/DateInput', () => ({
  DateInput: ({ value, onChange, ...aria }: { value: string; onChange: (v: string) => void; 'aria-label'?: string }) => (
    <input value={value} aria-label={aria['aria-label']} onChange={(e) => onChange(e.target.value)} />
  ),
}));

vi.mock('../api/session', () => ({
  useCurrentUser: () => ({ data: { companyId: 1, permissions, modules: ['Core', 'Integrations'] } }),
}));

function at<T>(list: readonly T[], index: number): T {
  const item = list[index];
  if (item === undefined) throw new Error(`Lipseste elementul ${index}`);
  return item;
}

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const messages = [
  {
    id: 11,
    anafId: 3001,
    kind: 'P',
    uploadIndex: 5001,
    issuerCif: '14399840',
    buyerCif: '18547290',
    createdAtAnaf: '2026-12-08T08:15:00Z',
    details: null,
    downloadedAt: '2026-12-08T09:00:00Z',
    zipAttachmentId: 70,
    handedOverAt: '2026-12-08T09:00:00Z',
    status: 3,
    requestId: null,
    sourceModule: null,
    sourceDocumentType: null,
    sourceDocumentId: null,
  },
  {
    id: 12,
    anafId: 3002,
    kind: 'T',
    uploadIndex: 5002,
    issuerCif: '18547290',
    buyerCif: '14399840',
    createdAtAnaf: '2026-12-08T08:20:00Z',
    details: null,
    downloadedAt: null,
    zipAttachmentId: null,
    handedOverAt: null,
    status: 1,
    requestId: 'a1b2c3d4-0000-0000-0000-000000000001',
    sourceModule: 'Sales',
    sourceDocumentType: 'Sales.Invoice',
    sourceDocumentId: 9102,
  },
];
const requests = [
  {
    id: 21,
    requestId: 'a1b2c3d4-0000-0000-0000-000000000002',
    kind: 1,
    sourceModule: 'Sales',
    sourceDocumentType: 'Sales.Invoice',
    sourceDocumentId: 9103,
    sourceAttempt: 1,
    status: 5,
    uploadIndex: null,
    downloadId: null,
    attempts: 3,
    nextAttemptAt: '2026-12-08T10:00:00Z',
    lastError: 'ANAF indisponibil',
    createdAt: '2026-12-08T08:00:00Z',
    responseMessageId: null,
    responseZipAttachmentId: null,
  },
  {
    id: 22,
    requestId: 'a1b2c3d4-0000-0000-0000-000000000003',
    kind: 1,
    sourceModule: 'Sales',
    sourceDocumentType: 'Sales.Invoice',
    sourceDocumentId: 9104,
    sourceAttempt: 2,
    status: 3,
    uploadIndex: 5004,
    downloadId: 9004,
    attempts: 1,
    nextAttemptAt: null,
    lastError: null,
    createdAt: '2026-12-08T08:05:00Z',
    responseMessageId: 13,
    responseZipAttachmentId: 71,
  },
];

function renderPage() {
  render(
    <MemoryRouter>
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <NotifierProvider>
          <SpvMessagesPage />
        </NotifierProvider>
      </QueryClientProvider>
    </MemoryRouter>,
  );
}

beforeEach(() => {
  permissions = ['Intg.Message.View', 'Intg.Message.Retry'];
  get.mockReset();
  post.mockReset();
  get.mockImplementation((path: string) => Promise.resolve(ok(path.endsWith('/messages') ? messages : requests)));
});

describe('SpvMessagesPage (i2-01)', () => {
  it('lists the messages with their document and the requests with the retry only on a transmission error', async () => {
    renderPage();
    const tables = await screen.findAllByRole('table');
    const messageRows = within(at(tables, 0)).getAllByRole('row');
    expect(within(at(messageRows, 1)).getByText('Factură primită')).toBeTruthy();
    expect(within(at(messageRows, 1)).getByText('Predat')).toBeTruthy();
    expect(within(at(messageRows, 1)).getByRole('link', { name: 'Inbox e-Factura' })).toBeTruthy();
    expect(within(at(messageRows, 1)).getByRole('button', { name: 'ZIP' })).toBeTruthy();
    expect(within(at(messageRows, 2)).getByRole('link', { name: 'Factură #9102' }).getAttribute('href')).toBe('/vanzari/facturi/9102');
    expect(within(at(messageRows, 2)).queryByRole('button', { name: 'ZIP' })).toBeNull();

    const requestRows = within(at(tables, 1)).getAllByRole('row');
    expect(within(at(requestRows, 1)).getByText('Eroare de transmitere')).toBeTruthy();
    expect(within(at(requestRows, 1)).getByText('ANAF indisponibil')).toBeTruthy();
    expect(within(at(requestRows, 1)).getByRole('button', { name: 'Reîncearcă' })).toBeTruthy();
    expect(within(at(requestRows, 2)).queryByRole('button', { name: 'Reîncearcă' })).toBeNull();
  });

  it('filters by kind on the server and retries a request with feedback', async () => {
    post.mockResolvedValue(ok(true));
    renderPage();
    await screen.findAllByRole('table');
    await userEvent.click(screen.getByRole('button', { name: 'Mesaj cumpărător' }));
    await waitFor(() => expect(get).toHaveBeenCalledWith('/api/integrations/anaf/messages', expect.objectContaining({ params: { query: { kind: 'R' } } })));

    await userEvent.click(screen.getByRole('button', { name: 'Reîncearcă' }));
    await waitFor(() => expect(post).toHaveBeenCalledWith('/api/integrations/anaf/requests/{id}/retry', { params: { path: { id: 21 } } }));
    await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Cererea pentru documentul #9103 se retrimite la următoarea rulare.'));
  });

  it('syncs now and reports the result', async () => {
    post.mockResolvedValue(ok({ listed: 3, handedOver: 2, downloadErrors: 0, error: null }));
    renderPage();
    await userEvent.click(await screen.findByRole('button', { name: 'Sincronizează acum' }));
    await waitFor(() => expect(screen.getByRole('status')).toHaveTextContent('Sincronizare încheiată: 3 mesaje în listă, 2 predate.'));
    expect(post).toHaveBeenCalledWith('/api/integrations/anaf/inbox/sync', {});
  });

  it('hides the actions without the retry permission', async () => {
    permissions = ['Intg.Message.View'];
    renderPage();
    await screen.findAllByRole('table');
    expect(screen.queryByRole('button', { name: 'Sincronizează acum' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Reîncearcă' })).toBeNull();
  });
});
