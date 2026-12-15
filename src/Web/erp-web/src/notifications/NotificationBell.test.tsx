import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NotificationBell, notificationTime } from './NotificationBell';

const get = vi.fn();
const post = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, POST: (path: string, init: unknown) => post(path, init) as unknown },
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const list = (unread: number) =>
  ok({
    unread,
    items: [
      {
        id: 11,
        typeCode: 'Core.LicenseExpiring',
        title: 'Licența expiră',
        body: 'În 30 de zile.',
        link: '/admin/licenta',
        entityType: null,
        entityId: null,
        createdAt: '2026-11-01T10:00:00Z',
        readAt: null,
      },
      {
        id: 10,
        typeCode: 'Core.ImportCompleted',
        title: 'Import terminat',
        body: null,
        link: null,
        entityType: null,
        entityId: null,
        createdAt: '2026-10-30T10:00:00Z',
        readAt: '2026-10-31T08:00:00Z',
      },
    ],
  });

function renderBell() {
  const router = createMemoryRouter([{ path: '*', element: <NotificationBell enabled /> }]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return router;
}

describe('clopoțelul de notificări', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    post.mockResolvedValue(ok(true));
  });

  it('arată insigna cu cele necitite și deschide lista', async () => {
    get.mockResolvedValue(list(1));
    renderBell();

    const button = await screen.findByRole('button', { name: 'Notificări (1 necitite)' });
    await userEvent.click(button);

    expect(screen.getByRole('dialog', { name: 'Notificări' })).toBeInTheDocument();
    expect(screen.getByText('Licența expiră')).toBeInTheDocument();
    expect(screen.getByText('Import terminat')).toBeInTheDocument();
  });

  it('o notificare necitită se marchează citită și deschide ecranul din legătură', async () => {
    get.mockResolvedValue(list(1));
    const router = renderBell();

    await userEvent.click(await screen.findByRole('button', { name: /Notificări/ }));
    await userEvent.click(screen.getByRole('button', { name: /Licența expiră/ }));

    await waitFor(() => expect(post).toHaveBeenCalledWith('/api/core/notifications/{id}/read', { params: { path: { id: 11 } } }));
    expect(router.state.location.pathname).toBe('/admin/licenta');
  });

  it('„Marchează toate ca citite” e oprit fără notificări necitite și cheamă API-ul altfel', async () => {
    get.mockResolvedValue(list(1));
    renderBell();

    await userEvent.click(await screen.findByRole('button', { name: /Notificări/ }));
    await userEvent.click(screen.getByRole('button', { name: 'Marchează toate ca citite' }));

    await waitFor(() => expect(post).toHaveBeenCalledWith('/api/core/notifications/read-all', undefined));
  });

  it('fără notificări spune că nu are', async () => {
    get.mockResolvedValue(ok({ unread: 0, items: [] }));
    renderBell();

    await userEvent.click(await screen.findByRole('button', { name: 'Notificări' }));

    expect(screen.getByText('Nu aveți notificări.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Marchează toate ca citite' })).toBeDisabled();
  });
});

describe('notificationTime', () => {
  it('arată ora pentru azi și data pentru zilele trecute, în fusul României', () => {
    const now = new Date('2026-11-15T12:00:00Z');
    expect(notificationTime('2026-11-15T07:05:00Z', now)).toBe('09:05');
    expect(notificationTime('2026-11-01T10:00:00Z', now)).toBe('01.11.2026');
  });
});
