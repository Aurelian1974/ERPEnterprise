import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges, useUnsavedChanges } from '../components/UnsavedChanges';
import { CustomersPage } from './CustomersPage';

const get = vi.hoisted(() => vi.fn());
const permissions = vi.hoisted(() => ({ list: ['Sales.CustomerTerms.Manage'] }));

vi.mock('../api/client', () => ({ api: { GET: get } }));
vi.mock('../api/session', () => ({ useCurrentUser: () => ({ data: { permissions: permissions.list, modules: ['Sales'] } }) }));
vi.mock('../inventory/LotPickers', () => ({
  PartnerPicker: ({ onChange }: { onChange: (p: { id: number; name: string }) => void }) => (
    <button type="button" onClick={() => onChange({ id: 3, name: 'Căutat SRL' })}>
      caută
    </button>
  ),
}));
// Formularul conditiilor, redus la ce conteaza aici: un camp cu modificari nesalvate.
vi.mock('./CustomerTermsPanel', async () => {
  const { useState } = await import('react');
  return {
    CustomerTermsPanel: () => {
      const [value, setValue] = useState('');
      useUnsavedChanges(value !== '');
      return <input aria-label="limita" value={value} onChange={(e) => setValue(e.target.value)} />;
    },
  };
});

const customer = (id: number, name: string) => ({
  partnerId: id,
  partnerCode: `C${id}`,
  partnerName: name,
  creditLimitAmount: null,
  isBlocked: false,
  cashOnly: false,
});

async function show() {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <CustomersPage />
    </QueryClientProvider>,
  );
  await screen.findByRole('heading', { level: 2, name: 'Alfa SRL' });
}

const heading = () => screen.getByRole('heading', { level: 2 }).textContent;
const limit = () => screen.getByLabelText<HTMLInputElement>('limita').value;
const answer = (discard: boolean) =>
  act(async () => {
    unsavedChanges.answer(discard);
    await Promise.resolve();
  });

describe('Vânzări › Clienți: alegerea altui client cu modificări nesalvate (UI-18)', () => {
  beforeEach(() => {
    permissions.list = ['Sales.CustomerTerms.Manage'];
    get.mockReset();
    get.mockImplementation((path: string) =>
      Promise.resolve({
        response: new Response(null, { status: 200 }),
        data: path.endsWith('former-credit-limits')
          ? [{ partnerId: 9, partnerCode: 'V9', partnerName: 'Vechi SRL', fiscalCode: null, creditLimit: '10000', blocksOverLimit: true }]
          : [customer(1, 'Alfa SRL'), customer(2, 'Beta SRL')],
      }),
    );
  });
  afterEach(() => unsavedChanges.clear());

  it.each([
    ['limitele vechi', 'Vechi SRL', 'Vechi SRL'],
    ['lista clienților', 'Beta SRL', 'Beta SRL'],
    ['căutare', 'caută', 'Căutat SRL'],
  ])('din %s: „Rămân” păstrează fișa și textul, renunțarea deschide clientul ales', async (_, button, name) => {
    await show();
    fireEvent.change(screen.getByLabelText('limita'), { target: { value: '7500' } });

    fireEvent.click(await screen.findByText(button, { selector: 'button' }));
    expect(unsavedChanges.isAsking()).toBe(true);
    await answer(false);
    expect([heading(), limit()]).toEqual(['Alfa SRL', '7500']);
    expect(unsavedChanges.isAsking()).toBe(false);

    fireEvent.click(screen.getByText(button, { selector: 'button' }));
    await answer(true);
    expect([heading(), limit()]).toEqual([name, '']);
  });

  it('filtrarea listei nu închide fișa cu modificări nesalvate', async () => {
    await show();
    fireEvent.change(screen.getByLabelText('limita'), { target: { value: '7500' } });
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'beta' } });
    expect([heading(), limit()]).toEqual(['Alfa SRL', '7500']);
    fireEvent.click(screen.getByRole('checkbox'));
    expect([heading(), limit()]).toEqual(['Alfa SRL', '7500']);
  });

  it('fără modificări, clientul deschis implicit urmează filtrul; cel ales rămâne', async () => {
    await show();
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'beta' } });
    expect(heading()).toBe('Beta SRL');
    fireEvent.click(screen.getByText('Beta SRL', { selector: 'button' }));
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'alfa' } });
    expect(heading()).toBe('Beta SRL');
  });

  it('reîncărcarea listei cu alt client pe primul rând nu schimbă fișa deschisă implicit cât are modificări nesalvate', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <CustomersPage />
      </QueryClientProvider>,
    );
    await screen.findByRole('heading', { level: 2, name: 'Alfa SRL' });
    const reload = async (names: [number, string][]) => {
      get.mockImplementation((path: string) =>
        Promise.resolve({
          response: new Response(null, { status: 200 }),
          data: path.endsWith('former-credit-limits') ? [] : names.map(([id, name]) => customer(id, name)),
        }),
      );
      await act(async () => {
        await client.refetchQueries();
      });
    };

    fireEvent.change(screen.getByLabelText('limita'), { target: { value: '7500' } });
    // Alt client ajunge primul, apoi clientul deschis dispare din listă: fișa și textul rămân.
    await reload([
      [5, 'Aaa Nou SRL'],
      [1, 'Alfa SRL'],
    ]);
    await screen.findByText('Aaa Nou SRL', { selector: 'button' });
    expect([heading(), limit()]).toEqual(['Alfa SRL', '7500']);
    await reload([[5, 'Aaa Nou SRL']]);
    await waitFor(() => expect(screen.queryByText('Alfa SRL', { selector: 'button' })).toBeNull());
    expect([heading(), limit()]).toEqual(['Alfa SRL', '7500']);

    // Fișa modificată rămâne aleasă și după ce modificările s-au salvat sau s-au scos, ca în celelalte ecrane (R202).
    fireEvent.change(screen.getByLabelText('limita'), { target: { value: '' } });
    await reload([[5, 'Aaa Nou SRL']]);
    expect(heading()).toBe('Alfa SRL');
    fireEvent.click(screen.getByText('Aaa Nou SRL', { selector: 'button' }));
    await screen.findByRole('heading', { level: 2, name: 'Aaa Nou SRL' });
  });

  it('fără dreptul de a modifica condițiile, limitele vechi nu se cer și nu apar', async () => {
    permissions.list = [];
    await show();
    expect(screen.queryByText('Vechi SRL')).toBeNull();
    expect(get.mock.calls.map((c) => c[0] as string)).toEqual(['/api/sales/customers']);
  });
});
