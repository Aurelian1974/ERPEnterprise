import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { ItemDetail } from './itemApi';
import { ItemTradeTab } from './ItemTradeTab';

const get = vi.fn();
const put = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, PUT: (path: string, init: unknown) => put(path, init) as unknown },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const item = (extra: Record<string, unknown> = {}) =>
  ({
    id: 7,
    cnCode: '22021000',
    itemFamilyId: 3,
    itemFamilyName: 'Apă',
    itemFamilyCnCode: '22011011',
    cnCodeOverridden: true,
    countryOfOriginCode: null,
    tradeInfoRowVersion: null,
    rowVersion: 'V1',
    ...extra,
  }) as unknown as ItemDetail;

function renderTab(detail: ItemDetail, canManage = true) {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <ItemTradeTab item={detail} canManage={canManage} onFamilySaved={() => undefined} />
    </QueryClientProvider>,
  );
}

describe('tab-ul Comerț exterior al articolului', () => {
  beforeEach(() => {
    get.mockReset();
    put.mockReset();
    put.mockResolvedValue(ok({ id: 7, rowVersion: 'AA==', itemFamilyId: 3, cnCode: '22011011', cnCodeOverridden: false }));
    get.mockResolvedValue(ok([{ id: 3, code: 'APA', name: 'Apă', cnCode: '22011011', isActive: true, activeItems: 2, followingItems: 1, rowVersion: 'AAAA' }]));
  });

  it('arată codul propriu și „Revino la codul familiei” îl readuce la cel al familiei', async () => {
    renderTab(item());
    expect(await screen.findByText('cod propriu al articolului', { exact: false })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Revino la codul familiei' }));
    await waitFor(() =>
      expect(put).toHaveBeenCalledWith('/api/core/items/{id}/family', {
        params: { path: { id: 7 } },
        body: { itemId: 7, familyId: 3, rowVersion: 'V1', resetCnCode: true },
      }),
    );
  });

  it('un articol care urmează familia arată de unde vine codul și nu oferă revenirea', async () => {
    renderTab(item({ cnCodeOverridden: false, cnCode: '22011011' }));
    expect(await screen.findByText(/moștenit de la familia Apă/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Revino la codul familiei' })).toBeNull();
  });

  it('salvează țara de origine cu litere mari și refuză o valoare nevalidă', async () => {
    renderTab(item());
    const origin = screen.getByLabelText(/Țara de origine/);
    await userEvent.type(origin, 'c');
    expect(screen.getByRole('alert')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Salvează' })).toBeDisabled();
    await userEvent.type(origin, 'n');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() =>
      expect(put).toHaveBeenCalledWith('/api/core/items/{id}/trade-info', {
        params: { path: { id: 7 } },
        body: { itemId: 7, countryOfOriginCode: 'CN', rowVersion: null },
      }),
    );
  });
});
