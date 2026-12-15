import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ItemPurchaseTab } from './ItemPurchaseTab';

const get = vi.fn();
const put = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, PUT: (path: string, init: unknown) => put(path, init) as unknown },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

function renderTab(canManage = true) {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <ItemPurchaseTab itemId={7} active canManage={canManage} />
    </QueryClientProvider>,
  );
}

describe('tab-ul Achiziții al articolului', () => {
  beforeEach(() => {
    get.mockReset();
    put.mockReset();
    get.mockResolvedValue(ok({ itemId: 7, isStockable: false, invoiceLineKind: null, rowVersion: null }));
    put.mockResolvedValue(ok({ itemId: 7, isStockable: false, invoiceLineKind: 3, rowVersion: 'AAAAAAAAB9E=' }));
  });

  it('marchează serviciul drept cost de achiziție și salvează cu versiunea curentă', async () => {
    renderTab();
    expect(await screen.findByLabelText('Serviciu obișnuit')).toBeChecked();
    expect(screen.getByRole('button', { name: 'Salvează' })).toBeDisabled();
    await userEvent.click(screen.getByLabelText(/Cost de achiziție/));
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() =>
      expect(put).toHaveBeenCalledWith('/api/purchasing/items/{itemId}/purchase-settings', {
        params: { path: { itemId: 7 } },
        body: { itemId: 7, invoiceLineKind: 3, rowVersion: null },
      }),
    );
    expect(await screen.findByLabelText(/Cost de achiziție/)).toBeChecked();
  });

  it('fără dreptul de configurare marcajul se vede doar citire', async () => {
    renderTab(false);
    expect(await screen.findByLabelText('Serviciu obișnuit')).toBeDisabled();
    expect(screen.queryByRole('button', { name: 'Salvează' })).toBeNull();
  });
});
