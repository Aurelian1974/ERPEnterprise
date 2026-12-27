import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { SavedViews } from './SavedViews';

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
vi.mock('../api/session', () => ({ useCurrentUser: () => ({ data: { companyId: 1, permissions: ['Core.ReportSchedule.Manage'] } }) }));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });

const view = (id: number, name: string, groupBy: number, extra: Record<string, unknown> = {}) => ({
  id,
  reportCode: 'purch.Spend',
  name,
  filtersJson: JSON.stringify({ groupBy }),
  columnsJson: null,
  sortJson: null,
  sharedWithRoleId: null,
  isDefault: false,
  isOwner: true,
  ownerName: 'Ana',
  rowVersion: 'AAAA',
  ...extra,
});

const isState = (value: unknown): value is { readonly groupBy: number } =>
  typeof value === 'object' && value !== null && typeof (value as { groupBy?: unknown }).groupBy === 'number';

function Host() {
  const [groupBy, setGroupBy] = useState(1);
  return (
    <>
      <output aria-label="stare">{groupBy}</output>
      <SavedViews reportCode="purch.Spend" state={{ groupBy }} onApply={(s) => setGroupBy(s.groupBy)} isState={isState} />
      <button type="button" onClick={() => setGroupBy(2)}>
        schimbă
      </button>
    </>
  );
}

function renderHost() {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <Host />
    </QueryClientProvider>,
  );
}

describe('vizualizările salvate ale unui raport', () => {
  beforeEach(() => {
    get.mockReset();
    put.mockReset();
    del.mockReset();
    put.mockResolvedValue(ok({ id: 7, rowVersion: 'V7' }));
    del.mockResolvedValue(ok(true));
  });

  it('aplică vizualizarea implicită la deschidere și una aleasă din listă', async () => {
    get.mockResolvedValue(ok([view(1, 'Pe articole', 2, { isDefault: true }), view(2, 'Pe furnizori', 1, { isOwner: false, ownerName: 'Bogdan' })]));
    renderHost();
    await waitFor(() => expect(screen.getByLabelText('stare').textContent).toBe('2'));

    await userEvent.selectOptions(screen.getByRole('combobox'), '2');
    expect(screen.getByLabelText('stare').textContent).toBe('1');
    // Vizualizarea altcuiva se folosește, dar nu se actualizează și nu se șterge.
    expect(screen.queryByRole('button', { name: 'Actualizează' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Șterge' })).toBeNull();
  });

  it('salvează starea curentă ca vizualizare nouă, cu numele și implicita aleasă', async () => {
    get.mockResolvedValue(ok([]));
    renderHost();
    await userEvent.click(await screen.findByRole('button', { name: 'Salvează vizualizarea' }));
    await userEvent.click(screen.getByRole('button', { name: 'schimbă' }));
    await userEvent.type(screen.getByLabelText('Denumirea vizualizării'), 'Săptămânal');
    await userEvent.click(screen.getByRole('checkbox'));
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));

    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({
      body: { id: null, reportCode: 'purch.Spend', name: 'Săptămânal', filtersJson: '{"groupBy":2}', isDefault: true },
    });
  });

  it('actualizează peste vizualizarea aleasă cu versiunea ei și o poate șterge', async () => {
    get.mockResolvedValue(ok([view(5, 'Lunar', 2)]));
    put.mockResolvedValue(ok({ id: 5, rowVersion: 'V5' }));
    renderHost();
    await screen.findByRole('option', { name: 'Lunar' });
    await userEvent.selectOptions(screen.getByRole('combobox'), '5');
    await userEvent.click(screen.getByRole('button', { name: 'Actualizează' }));
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({ body: { id: 5, name: 'Lunar', rowVersion: 'AAAA' } });

    await userEvent.click(await screen.findByRole('button', { name: 'Șterge' }));
    await waitFor(() => expect(del).toHaveBeenCalledWith('/api/core/report-views/{id}', { params: { path: { id: 5 } } }));
  });

  it('arată Programare doar pentru o vizualizare proprie aleasă, cu dreptul de programare', async () => {
    get.mockImplementation((path: string) =>
      Promise.resolve(path === '/api/core/report-schedules' ? ok([]) : ok([view(5, 'Lunar', 2), view(6, 'A altuia', 1, { isOwner: false })])),
    );
    renderHost();
    await screen.findByRole('option', { name: 'Lunar' });
    expect(screen.queryByRole('button', { name: 'Programare' })).toBeNull();
    await userEvent.selectOptions(screen.getByRole('combobox'), '6');
    expect(screen.queryByRole('button', { name: 'Programare' })).toBeNull();
    await userEvent.selectOptions(screen.getByRole('combobox'), '5');
    await userEvent.click(screen.getByRole('button', { name: 'Programare' }));
    expect(await screen.findByText('Trimitere programată pe email')).toBeInTheDocument();
  });

  it('ignoră o vizualizare cu JSON stricat fără a strica ecranul', async () => {
    get.mockResolvedValue(ok([view(3, 'Veche', 1, { filtersJson: '{nu e json', isDefault: true })]));
    renderHost();
    await screen.findByRole('option', { name: /Veche/ });
    expect(screen.getByLabelText('stare').textContent).toBe('1');
  });
});
