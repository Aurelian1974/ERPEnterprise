import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { SubstitutesPanel } from './SubstitutesPanel';

const get = vi.fn();
const put = vi.fn();
const del = vi.fn();

vi.mock('../api/client', () => ({
  api: {
    GET: (path: string, init: unknown) => get(path, init) as unknown,
    PUT: (path: string, init: unknown) => put(path, init) as unknown,
    DELETE: (path: string, init: unknown) => del(path, init) as unknown,
  },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const substitute = {
  id: 4,
  userId: 1,
  userName: 'dan',
  substituteUserId: 2,
  substituteName: 'Bogdan',
  validFrom: '2026-12-01',
  validTo: '2026-12-20',
  reason: 'Concediu',
  isCurrent: true,
  rowVersion: 'AAAA',
};

function renderPanel() {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <SubstitutesPanel userId={1} active />
    </QueryClientProvider>,
  );
}

describe('înlocuitorii aprobatorului', () => {
  beforeEach(() => {
    get.mockReset();
    put.mockReset();
    del.mockReset();
    put.mockResolvedValue(ok(5));
    del.mockResolvedValue(ok(true));
    get.mockImplementation((path: string) =>
      Promise.resolve(
        path === '/api/core/users'
          ? ok({
              items: [
                { id: 1, displayName: 'Dan', isActive: true },
                { id: 2, displayName: 'Bogdan', isActive: true },
                { id: 3, displayName: 'Inactiv', isActive: false },
              ],
              total: 3,
              counters: {},
            })
          : ok([substitute]),
      ),
    );
  });

  it('arată perioada, motivul și marchează înlocuirea în curs', async () => {
    renderPanel();
    expect(await screen.findByText('Bogdan')).toBeInTheDocument();
    expect(screen.getByText('(în curs)')).toBeInTheDocument();
    expect(screen.getByText(/Concediu/)).toBeInTheDocument();
  });

  it('șterge o înlocuire', async () => {
    renderPanel();
    await userEvent.click(await screen.findByRole('button', { name: 'Șterge' }));
    await waitFor(() => expect(del).toHaveBeenCalledWith('/api/core/approver-substitutes/{id}', { params: { path: { id: 4 } } }));
  });

  it('adaugă o înlocuire cu utilizatorul ales; aprobatorul și cei inactivi nu se oferă', async () => {
    renderPanel();
    await userEvent.click(await screen.findByRole('button', { name: 'Adaugă înlocuitor' }));
    const save = screen.getByRole('button', { name: 'Salvează' });
    expect(save).toBeDisabled();
    expect(screen.queryByRole('button', { name: 'Dan' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Inactiv' })).toBeNull();
    await userEvent.click(await screen.findByRole('button', { name: 'Bogdan' }));
    await userEvent.click(save);
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({ body: { id: null, userId: 1, substituteUserId: 2, reason: null, rowVersion: null } });
  });
});
