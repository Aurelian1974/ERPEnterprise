import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, Outlet, RouterProvider } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { ItemFamiliesPage } from './ItemFamiliesPage';

const get = vi.fn();
const put = vi.fn();

vi.mock('../api/client', () => ({
  api: { GET: (path: string, init: unknown) => get(path, init) as unknown, PUT: (path: string, init: unknown) => put(path, init) as unknown },
}));

// Selectorul NC8 (Syncfusion, cautare pe server) nu se monteaza in jsdom: aici e un camp simplu care intoarce codul ales.
vi.mock('./CnCodePicker', () => ({
  CnCodePicker: ({ value, onChange }: { value: string | null; onChange: (code: string | null) => void }) => (
    <input aria-label="Cod NC8" value={value ?? ''} onChange={(e) => onChange(e.target.value === '' ? null : e.target.value)} />
  ),
}));

const ok = <T,>(data: T) => ({ data, response: new Response(null, { status: 200 }) });
const family = {
  id: 3,
  code: 'APA',
  name: 'Apă',
  cnCode: '22011011',
  isActive: true,
  activeItems: 5,
  followingItems: 4,
  rowVersion: 'AAAA',
  axes: 'Mărime',
  variantCreationMode: 1,
  isLocked: false,
};
const detail = {
  id: 3,
  code: 'APA',
  name: 'Apă',
  cnCode: '22011011',
  isActive: true,
  rowVersion: 'AAAA',
  axis1AttributeId: 7,
  axis2AttributeId: null,
  axis3AttributeId: null,
  variantCreationMode: 1,
  collapseSingleGroup: false,
  nameTemplate: null,
  skuTemplate: '{ITEM}-{AX1}',
  lockedAt: null,
  activeItems: 5,
  followingItems: 4,
  attributes: [],
  stockLevels: [],
  defaults: [],
};
const sizeAttribute = {
  id: 7,
  code: 'MARIME',
  name: 'Mărime',
  dataType: 3,
  valueListId: 2,
  valueListName: 'Mărimi',
  isActive: true,
  sortOrder: 10,
  axisFamilies: 1,
  rowVersion: 'CCCC',
};

function renderPage(permissions: string[]) {
  const user = { permissions } as unknown as CurrentUser;
  const router = createMemoryRouter([{ path: '/', Component: () => <Outlet context={user} />, children: [{ index: true, element: <ItemFamiliesPage /> }] }]);
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <RouterProvider router={router} />
    </QueryClientProvider>,
  );
}

describe('familiile de articole', () => {
  beforeEach(() => {
    get.mockReset();
    put.mockReset();
    put.mockResolvedValue(ok({ id: 3, rowVersion: 'BBBB', updatedItems: 4 }));
    get.mockImplementation((path: string) =>
      Promise.resolve(
        path === '/api/core/item-families'
          ? ok([family])
          : path === '/api/core/item-families/{id}'
            ? ok(detail)
            : path === '/api/core/item-attributes'
              ? ok([sizeAttribute])
              : path === '/api/core/value-lists/{id}'
                ? ok({
                    list: { id: 2, code: 'MARIMI', name: 'Mărimi', isActive: true, groups: 0, vals: 1, rowVersion: 'D' },
                    groups: [],
                    values: [{ id: 9, valueListId: 2, code: 'M', name: 'M', isActive: true, sortOrder: 1, rowVersion: 'E' }],
                  })
                : ok({ willChange: 4, keepOwn: 1 }),
      ),
    );
  });

  it('arată familiile cu câte articole urmează codul NC8', async () => {
    renderPage(['Core.ItemFamily.Manage']);
    expect(await screen.findByText('Apă')).toBeInTheDocument();
    expect(screen.getByText('5 active, 4 urmează codul familiei')).toBeInTheDocument();
    expect(screen.getByText('Mărime')).toBeInTheDocument();
  });

  it('o familie nouă se salvează cu axa, șabloanele și modul ales', async () => {
    renderPage(['Core.ItemFamily.Manage']);
    await userEvent.click(await screen.findByRole('button', { name: 'Adaugă familie' }));
    await userEvent.type(await screen.findByLabelText('Cod'), 'TRICOU');
    await userEvent.type(screen.getByLabelText('Denumire'), 'Tricouri');
    await userEvent.selectOptions(screen.getByLabelText('Axa 1'), '7');
    await userEvent.click(screen.getByLabelText('Imediat (toate combinațiile permise)'));
    await userEvent.type(screen.getByLabelText('Șablon SKU'), '{{ITEM}-{{AX1}');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({
      body: {
        id: null,
        code: 'TRICOU',
        axis1AttributeId: 7,
        variantCreationMode: 2,
        skuTemplate: '{ITEM}-{AX1}',
        attributes: [],
        stockLevels: [],
        defaults: [],
      },
    });
  });

  it('un cod NC8 schimbat arată întâi efectul și se salvează abia la confirmare', async () => {
    renderPage(['Core.ItemFamily.Manage']);
    await userEvent.click(await screen.findByRole('button', { name: 'Modifică' }));
    const cn = await screen.findByLabelText('Cod NC8');
    await userEvent.clear(cn);
    await userEvent.type(cn, '22011019');
    await userEvent.click(screen.getByRole('button', { name: 'Salvează' }));

    expect(await screen.findByText(/se aplică la 4 articole; 1 rămân cu codul propriu/)).toBeInTheDocument();
    expect(put).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole('button', { name: 'Confirmă și salvează' }));
    await waitFor(() => expect(put).toHaveBeenCalledTimes(1));
    expect(put.mock.calls[0]?.[1]).toMatchObject({ body: { id: 3, code: 'APA', cnCode: '22011019', rowVersion: 'AAAA' } });
  });

  it('fără dreptul de administrare nu oferă adăugarea și modificarea', async () => {
    renderPage(['Core.Item.View']);
    await screen.findByText('Apă');
    expect(screen.queryByRole('button', { name: 'Adaugă familie' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Modifică' })).toBeNull();
  });
});
