import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { AddressCityPage } from './AddressCityPage';

const get = vi.fn();
const put = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, PUT: (path: string, init: unknown) => put(path, init) as unknown },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const responses: Record<string, unknown> = {
  '/api/core/me': { permissions: ['Core.Partner.Manage'], modules: ['Core'], companyId: 1 },
  '/api/core/addresses/unresolved/partners': [
    {
      kind: 6,
      id: 41,
      ownerId: 7,
      ownerCode: 'P007',
      ownerName: 'Client SRL',
      label: 'Depozit',
      address: 'Str. Mare 1',
      countyCode: 'SV',
      city: 'Suceva',
      proposals: [{ sirutaCode: 146272, name: 'Suceava' }],
    },
  ],
};

describe('adrese fără localitate SIRUTA (N1.8)', () => {
  it('arată numai partenerii pentru cine nu administrează firma și leagă adresa de propunerea aleasă', async () => {
    get.mockImplementation((path: string) => Promise.resolve(ok(responses[path])));
    put.mockResolvedValue(ok(undefined));
    render(
      <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
        <AddressCityPage />
      </QueryClientProvider>,
    );

    await userEvent.click(await screen.findByRole('button', { name: 'Suceava' }));

    expect(put).toHaveBeenCalledWith('/api/core/addresses/partner-city', { body: { partnerId: 7, addressId: 41, citySirutaCode: 146272 } });
    expect(screen.queryByText('Organizația firmei curente')).not.toBeInTheDocument();
    expect(get).not.toHaveBeenCalledWith('/api/core/addresses/unresolved/organization', expect.anything());
  });
});
