import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { describe, expect, it, vi } from 'vitest';
import { CnCodesPage } from './ImportPages';

const get = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const responses: Record<string, unknown> = {
  '/api/core/cn-codes': [
    {
      key: '38011010',
      code: '38011010',
      kind: 5,
      parentKey: '380110',
      dashLevel: 2,
      nameRo: 'Grafit artificial, sub formă de pulbere',
      nameEn: 'Powder',
      supplementaryUom: null,
      validFrom: '2026-01-01',
      validTo: null,
      hasChildren: false,
    },
  ],
  '/api/core/cn-codes/review': [],
  '/api/core/cn-codes/{key}/history': [
    {
      code: '38011010',
      nameRo: 'Grafit artificial, sub formă de pulbere',
      nameEn: 'Powder',
      supplementaryUom: null,
      validFrom: '2026-01-01',
      validTo: null,
      sourceVersion: 2026,
    },
    {
      code: '38011010',
      nameRo: 'Grafit artificial',
      nameEn: 'Artificial graphite',
      supplementaryUom: 'kg',
      validFrom: '2025-01-01',
      validTo: '2025-12-31',
      sourceVersion: 2025,
    },
  ],
};

describe('nomenclatura combinată › istoricul codului (N1.5)', () => {
  it('arată perioadele codului ales, cu denumirea din fiecare perioadă', async () => {
    get.mockImplementation((path: string) => Promise.resolve(ok(responses[path])));
    const router = createMemoryRouter([{ path: '/', element: <CnCodesPage /> }]);
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <RouterProvider router={router} />
      </QueryClientProvider>,
    );

    await userEvent.click(await screen.findByRole('button', { name: 'Istoricul codului 3801 10 10' }));

    expect(await screen.findByText('Grafit artificial')).toBeInTheDocument();
    expect(screen.getByText('31.12.2025')).toBeInTheDocument();
    expect(screen.getByText('în vigoare')).toBeInTheDocument();
    expect(get).toHaveBeenCalledWith('/api/core/cn-codes/{key}/history', expect.objectContaining({ params: { path: { key: '38011010' } } }));
  });
});
