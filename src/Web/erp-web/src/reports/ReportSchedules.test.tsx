import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ReportSchedules, scheduleSummary } from './ReportSchedules';

const get = vi.fn();
const put = vi.fn();
const post = vi.fn();
const del = vi.fn();

vi.mock('../api/client', () => ({
  api: {
    GET: (path: string, init: unknown) => get(path, init) as unknown,
    PUT: (path: string, init: unknown) => put(path, init) as unknown,
    POST: (path: string, init: unknown) => post(path, init) as unknown,
    DELETE: (path: string, init: unknown) => del(path, init) as unknown,
  },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const schedule = (extra: Record<string, unknown> = {}) => ({
  id: 4,
  reportViewId: 9,
  viewName: 'Lunar',
  reportCode: 'purch.Spend',
  frequency: 2,
  runTime: '08:30',
  dayOfWeek: 1,
  dayOfMonth: null,
  format: 3,
  sendOnlyIfRows: false,
  isActive: true,
  nextRunAt: '2026-12-07T06:30:00Z',
  lastRunAt: '2026-11-30T06:30:00Z',
  lastStatus: 3,
  lastMessage: null,
  rowVersion: 'AAAA',
  recipients: [{ userId: 2, displayName: 'Bogdan', email: 'b@exemplu.ro' }],
  ...extra,
});

function renderPanel() {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <ReportSchedules viewId={9} />
    </QueryClientProvider>,
  );
}

describe('programarea trimiterii rapoartelor', () => {
  beforeEach(() => {
    get.mockReset();
    put.mockReset();
    post.mockReset();
    del.mockReset();
    put.mockResolvedValue(ok(5));
    post.mockResolvedValue(ok(true));
    del.mockResolvedValue(ok(true));
    get.mockImplementation((path: string) =>
      Promise.resolve(
        path === '/api/core/users'
          ? ok({
              items: [
                { id: 2, displayName: 'Bogdan', email: 'b@exemplu.ro', isActive: true },
                { id: 3, displayName: 'Fără email', email: null, isActive: true },
              ],
              total: 2,
              counters: {},
            })
          : ok([schedule()]),
      ),
    );
  });

  it('descrie programarea și arată ultimul rezultat', async () => {
    renderPanel();
    expect(await screen.findByText(/Luni la 08:30 · PDF · Bogdan/)).toBeInTheDocument();
    expect(screen.getByText(/trimis parțial/)).toBeInTheDocument();
    expect(scheduleSummary({ frequency: 3, runTime: '10:00', dayOfWeek: null, dayOfMonth: 15 })).toBe('Ziua 15 a lunii la 10:00');
    expect(scheduleSummary({ frequency: 1, runTime: '09:00', dayOfWeek: null, dayOfMonth: null })).toBe('Zilnic la 09:00');
  });

  it('bifa Activă oprește și repornește programarea', async () => {
    renderPanel();
    const box = await screen.findByRole('checkbox', { name: /Activă: Luni la 08:30/ });
    expect(box).toBeChecked();
    await userEvent.click(box);
    await waitFor(() =>
      expect(post).toHaveBeenCalledWith('/api/core/report-schedules/{id}/active', { params: { path: { id: 4 } }, body: { isActive: false } }),
    );
  });

  it('creează o programare nouă cu destinatarii aleși; utilizatorii fără email nu se oferă', async () => {
    renderPanel();
    await userEvent.click(await screen.findByRole('button', { name: 'Programare nouă' }));
    expect(screen.queryByText('Fără email')).toBeNull();
    const save = screen.getByRole('button', { name: 'Salvează' });
    expect(save).toBeDisabled();
    await userEvent.click(await screen.findByRole('checkbox', { name: /Bogdan b@exemplu.ro/ }));
    await userEvent.selectOptions(screen.getByLabelText('Frecvență'), String(3));
    await userEvent.clear(screen.getByLabelText(/Ziua lunii/));
    await userEvent.type(screen.getByLabelText(/Ziua lunii/), '15');
    await userEvent.click(save);
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({
      body: { id: null, reportViewId: 9, frequency: 3, dayOfMonth: 15, dayOfWeek: null, format: 3, isActive: true, recipientIds: [2] },
    });
  });

  it('șterge o programare', async () => {
    renderPanel();
    await userEvent.click(await screen.findByRole('button', { name: 'Șterge' }));
    await waitFor(() => expect(del).toHaveBeenCalledWith('/api/core/report-schedules/{id}', { params: { path: { id: 4 } } }));
  });
});
