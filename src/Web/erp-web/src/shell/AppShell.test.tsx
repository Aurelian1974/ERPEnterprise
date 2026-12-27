import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { beforeEach, expect, it, vi } from 'vitest';
import { t } from '../i18n';
import { AppShell } from './AppShell';

// Cadrul aplicației: o recitire eșuată a utilizatorului curent nu ia ecranul cu tot cu ce e scris în el (R235).

const get = vi.hoisted(() => vi.fn());
vi.mock('../api/client', () => ({ api: { GET: get }, antiforgeryToken: () => Promise.resolve('') }));
vi.mock('./Header', () => ({ Header: () => <header /> }));
vi.mock('./Sidebar', () => ({ Sidebar: () => <nav /> }));

const me = { data: { companyId: 0, permissions: [] }, response: new Response(null, { status: 200 }) };
const show = () => {
  const client = new QueryClient();
  const router = createMemoryRouter([{ path: '/', element: <AppShell />, children: [{ index: true, element: <input aria-label="notă" /> }] }]);
  render(
    <QueryClientProvider client={client}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
  return client;
};

beforeEach(() => get.mockReset());

it('recitirea eșuată păstrează ecranul și ce e scris în el, cu anunț și reîncercare', async () => {
  get.mockResolvedValueOnce(me);
  const client = show();
  fireEvent.change(await screen.findByLabelText('notă'), { target: { value: 'nesalvat' } });
  get.mockRejectedValueOnce(new Error('Fără rețea'));
  await act(() => client.invalidateQueries());
  expect(await screen.findByText(t('app.reloadError'))).toBeInTheDocument();
  expect(screen.getByLabelText('notă')).toHaveValue('nesalvat');
  get.mockResolvedValue(me);
  fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
  await waitFor(() => expect(screen.queryByRole('alert')).toBeNull());
  expect(screen.getByLabelText('notă')).toHaveValue('nesalvat');
});

it('prima citire eșuată arată eroarea, fără ecran; reîncercarea îl deschide', async () => {
  get.mockRejectedValueOnce(new Error('Fără rețea'));
  show();
  expect(await screen.findByRole('alert')).toHaveTextContent(t('app.loadError'));
  expect(screen.queryByLabelText('notă')).toBeNull();
  get.mockResolvedValue(me);
  fireEvent.click(screen.getByRole('button', { name: t('app.retry') }));
  expect(await screen.findByLabelText('notă')).toBeInTheDocument();
});
