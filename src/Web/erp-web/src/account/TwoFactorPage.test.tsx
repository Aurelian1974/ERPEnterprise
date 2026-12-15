import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { TwoFactorPage } from './TwoFactorPage';

const get = vi.fn();

vi.mock('../api/client', () => ({ api: { GET: (path: string, init: unknown) => get(path, init) as unknown, POST: vi.fn() } }));
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

function renderPage() {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <TwoFactorPage />
    </QueryClientProvider>,
  );
}

describe('autentificarea în doi pași', () => {
  beforeEach(() => {
    get.mockReset();
  });

  it('la eroarea de încărcare arată „Reîncearcă” și reîncarcă starea', async () => {
    get.mockResolvedValueOnce({ error: { title: 'x' }, response: new Response(null, { status: 500 }) });
    get.mockResolvedValueOnce({
      data: { enabled: true, required: true, sharedKey: null, qrSvg: null },
      response: new Response(null, { status: 200 }),
    });

    renderPage();
    await userEvent.click(await screen.findByRole('button', { name: 'Reîncearcă' }));

    expect(await screen.findByText(/este obligatorie pentru acest cont/)).toBeInTheDocument();
    expect(get).toHaveBeenCalledTimes(2);
  });
});
