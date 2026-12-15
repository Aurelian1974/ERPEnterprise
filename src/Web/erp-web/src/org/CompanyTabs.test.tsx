import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { CompanyHistoryTab, CompanyVersionsTab } from './CompanyTabs';

const get = vi.fn();

vi.mock('../api/client', () => ({ api: { GET: (path: string, init: unknown) => get(path, init) as unknown } }));
vi.mock('@syncfusion/ej2-react-notifications', () => ({ ToastComponent: () => null }));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const version = {
  id: 1,
  validFrom: '1900-01-01',
  validTo: null,
  name: 'Exemplu SRL',
  vatPayer: true,
  vatOnCollection: false,
  tradeRegisterNo: 'J40/1234/2015',
  shareCapital: '12345678901234.50',
  address: 'Str. 1',
  city: 'București',
  countyCode: 'B',
  countryCode: 'RO',
  postalCode: null,
  modifiedByName: 'Ana',
  modifiedAt: '2026-11-01T10:00:00Z',
};

function renderTab(node: React.ReactNode) {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter>{node}</MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('tab-urile fișei firmei', () => {
  beforeEach(() => {
    get.mockReset();
  });

  it('cer datele pe perioade pe firma afișată și formatează capitalul din șir', async () => {
    get.mockResolvedValue(ok([version]));

    renderTab(<CompanyVersionsTab companyId={5} active />);

    expect(await screen.findByText(/12\.345\.678\.901\.234,50 lei/)).toBeInTheDocument();
    expect(get).toHaveBeenCalledWith('/api/core/companies/{id}/versions', expect.objectContaining({ headers: { 'X-Company-Id': '5' } }));
  });

  it('cer istoricul pe firma afișată', async () => {
    get.mockResolvedValue(ok([]));

    renderTab(<CompanyHistoryTab companyId={7} active canAudit={false} />);

    expect(await screen.findByText('Nicio modificare înregistrată pentru firmă.')).toBeInTheDocument();
    expect(get).toHaveBeenCalledWith('/api/core/companies/{id}/history', expect.objectContaining({ headers: { 'X-Company-Id': '7' } }));
  });
});
